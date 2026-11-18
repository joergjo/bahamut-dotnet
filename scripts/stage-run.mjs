// Browser-driven stage run (increments 14, 17): plays a scenario through the web UI the way the presenter does,
// checks that every rationale in the feed and inbox is the model's text from the cache, and can record the run as a
// fallback video.
//
//   node scripts/stage-run.mjs [--scenario=<name>] [--record=<file.mp4|file.webm>] [--hold=<seconds>] [--shots=<dir>] [--allow-template]
//
// Needs the demo started with scripts/demo.sh start (panel mode, live inbox) for the same scenario, and Google Chrome.
// No npm packages: Node 24 talks to headless Chrome over the DevTools protocol.
//   --scenario seismic-after-blast (default; acts 2-5) or methane-section-2 (the reserve scenario, decision 0011);
//              must match the scenario demo.sh started (scripts/demo.sh start --scenario=<name>)
//   --record   records the browser tab (1920x1080) as a video: mp4 when Chrome can encode it, else webm
//   --hold     seconds to stay on each page at the pauses, as narration time in the video (default 0; 8 with --record)
//   --shots    screenshots of the feed, map, inbox and panel at the pauses, the inbox gate and the end
//   --allow-template  do not fail when a rationale is template text (rehearsal with --no-llm)
import { spawn } from 'node:child_process';
import { mkdtemp, mkdir, rm, writeFile, appendFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const option = name => process.argv.find(a => a.startsWith(`--${name}=`))?.slice(name.length + 3);
const record = option('record');
const hold = Number(option('hold') ?? (record ? 8 : 0)) * 1000;
const shots = option('shots');
const scenario = option('scenario') ?? 'seismic-after-blast';
const allowTemplate = process.argv.includes('--allow-template');
const web = `http://localhost:${process.env.BAHAMUT_WEB_PORT ?? 5080}`;
const chromePath = process.env.CHROME ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const port = 9300 + Math.floor(Math.random() * 500);
const sleep = ms => new Promise(r => setTimeout(r, ms));
const log = (...a) => console.log(`[stage-run ${new Date().toISOString().slice(11, 19)}]`, ...a);
const failures = [];

// What each scenario looks like on stage: a crew that appears on the map right after the start (to catch a
// mismatch with the scenario demo.sh started), the rationales the feed must hold at the end, and the show itself.
const scenarios = {
    'seismic-after-blast': { crew: 'crew-a', rationales: 6, prompts: 4, show: showSeismicAfterBlast },
    'methane-section-2': { crew: 'crew-c', rationales: 5, prompts: 4, show: showMethaneSection2 },
};
const plan = scenarios[scenario];
if (!plan) {
    console.error(`[stage-run] unknown scenario '${scenario}'; known: ${Object.keys(scenarios).join(', ')}`);
    process.exit(64);
}

// ---- Chrome and the DevTools protocol -------------------------------------------------------------------
const profile = await mkdtemp(join(tmpdir(), 'bahamut-stage-run-'));
const chrome = spawn(chromePath, [
    '--headless=new', `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`,
    '--no-first-run', '--no-default-browser-check', '--window-size=1920,1080', '--autoplay-policy=no-user-gesture-required',
    'about:blank',
], { stdio: 'ignore' });
const cleanup = async () => { chrome.kill(); await sleep(300); await rm(profile, { recursive: true, force: true }); };

async function connect(url) {
    const ws = new WebSocket(url);
    await new Promise((resolve, reject) => { ws.addEventListener('open', resolve, { once: true }); ws.addEventListener('error', reject, { once: true }); });
    let id = 0;
    const pending = new Map();
    const handlers = new Map();
    ws.addEventListener('message', e => {
        const m = JSON.parse(e.data);
        if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); }
        else if (m.method && handlers.has(m.method)) handlers.get(m.method)(m.params);
    });
    const send = (method, params = {}) => new Promise((resolve, reject) => {
        const i = ++id;
        const timer = setTimeout(() => { pending.delete(i); reject(new Error(`${method}: no answer from Chrome within 30 s`)); }, 30_000);
        pending.set(i, m => { clearTimeout(timer); m.error ? reject(new Error(`${method}: ${m.error.message}`)) : resolve(m.result); });
        ws.send(JSON.stringify({ id: i, method, params }));
    });
    const evaluate = async expression => {
        const r = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
        if (r.exceptionDetails) throw new Error(`${expression.slice(0, 80)}: ${r.exceptionDetails.exception?.description ?? r.exceptionDetails.text}`);
        return r.result.value;
    };
    return { send, evaluate, on: (method, fn) => handlers.set(method, fn), close: () => ws.close() };
}

// Each tab gets its own window: a tab hidden behind another stops rendering (no screencast frames, no recording).
let browser;
async function newTab() {
    for (let i = 0; i < 100; i++) {
        try {
            browser ??= await connect((await (await fetch(`http://localhost:${port}/json/version`)).json()).webSocketDebuggerUrl);
            const { targetId } = await browser.send('Target.createTarget', { url: 'about:blank', newWindow: true });
            const tab = await connect(`ws://localhost:${port}/devtools/page/${targetId}`);
            await tab.send('Emulation.setDeviceMetricsOverride', { width: 1920, height: 1080, deviceScaleFactor: 1, mobile: false });
            await tab.send('Page.enable');
            await tab.send('Runtime.enable');
            return tab;
        } catch { await sleep(100); }
    }

    throw new Error(`Chrome did not start (${chromePath}); set CHROME to its path`);
}

// ---- Recording: screencast frames of the show tab are drawn onto a canvas in a second tab, whose stream a
// MediaRecorder encodes in real time. ---------------------------------------------------------------------
async function startRecording(show) {
    const recorder = await newTab();
    const type = await recorder.evaluate(`(() => {
        const c = document.createElement('canvas'); c.width = 1920; c.height = 1080; document.body.appendChild(c);
        const ctx = c.getContext('2d'); ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, 1920, 1080);
        const type = ['video/mp4;codecs=avc1.640028', 'video/mp4', 'video/webm;codecs=vp9', 'video/webm'].find(t => MediaRecorder.isTypeSupported(t));
        const rec = new MediaRecorder(c.captureStream(25), { mimeType: type, videoBitsPerSecond: 3_000_000 });
        window.chunks = []; rec.ondataavailable = e => e.data.size && window.chunks.push(e.data); rec.start(1000);
        window.rec = rec;
        window.draw = src => new Promise(r => { const i = new Image(); i.onload = () => { ctx.drawImage(i, 0, 0, 1920, 1080); r(); }; i.onerror = r; i.src = src; });
        return type;
    })()`);
    let drawing = Promise.resolve();
    let frames = 0;
    show.on('Page.screencastFrame', p => {
        show.send('Page.screencastFrameAck', { sessionId: p.sessionId }).catch(() => {});
        frames++;
        drawing = drawing.then(() => recorder.evaluate(`draw('data:image/jpeg;base64,${p.data}')`)).catch(() => {});
    });
    await show.send('Page.startScreencast', { format: 'jpeg', quality: 80, maxWidth: 1920, maxHeight: 1080, everyNthFrame: 1 });
    log(`recording (${type})`);
    return async file => {
        await show.send('Page.stopScreencast');
        await drawing;
        await sleep(1500);
        const size = await recorder.evaluate(`new Promise(r => { rec.onstop = () => { window.blob = new Blob(chunks, { type: rec.mimeType }); r(blob.size); }; rec.stop(); })`);
        await writeFile(file, Buffer.alloc(0));
        const step = 4 * 1024 * 1024;
        for (let at = 0; at < size; at += step) {
            const part = await recorder.evaluate(`blob.slice(${at}, ${at + step}).arrayBuffer().then(b => { let s = ''; const u = new Uint8Array(b); for (let i = 0; i < u.length; i += 32768) s += String.fromCharCode(...u.subarray(i, i + 32768)); return btoa(s); })`);
            await appendFile(file, Buffer.from(part, 'base64'));
        }

        log(`video written: ${file} (${(size / 1024 / 1024).toFixed(1)} MB, ${type}, ${frames} screen updates)`);
        if (size === 0) throw new Error('the recording is empty');
        recorder.close();
    };
}

// ---- The show ---------------------------------------------------------------------------------------------
// Acts 2-5 of the main scenario.
async function showSeismicAfterBlast({ open, waitFor, click, evaluate, tour, approveAtGate, state }) {
    // Acts 2 and 3: blast, seismic events, the risk recommendation and the rejected ramp route (T+12:00); then a pause.
    await open('map');
    await waitFor('the rejected ramp route on the map', "!!document.querySelector('.rejected-route.recent')", 90);
    await sleep(hold);
    await open('panel');
    await waitFor('paused', `${state} === 'paused'`, 90);
    await tour('act2');
    await click('Continue');

    // Act 4: the simulator waits at T+15:00 for the safety officer (the inbox badge in the navigation lights up).
    await approveAtGate('act4');

    // Act 5: the presenter disconnects the cloud link, then kills fleet dispatch.
    await open('map');
    await sleep(hold);
    await open('panel');
    await waitFor('the cloud-link gate', "document.querySelector('button.expected')?.textContent.trim() === 'Disconnect'", 120);
    await tour('act5');
    await click('Disconnect');
    await waitFor('the kill-switch gate', "document.querySelector('button.expected')?.textContent.trim() === 'Kill'", 120);
    await sleep(hold / 2);
    await evaluate("document.querySelector('button.expected').click(); true");
}

// The reserve scenario (decision 0011): fused orange at T+06:00, withdrawal at the T+08:00 gate, the gas lock at T+10:00.
async function showMethaneSection2({ open, waitFor, click, tour, approveAtGate, state }) {
    // Yellow methane, the failing fan and crew-c add up to orange: Safety Risk recommends withdrawal; then a pause.
    await open('map');
    await waitFor('section-2 at orange on the map', "[...document.querySelectorAll('svg text')].some(t => t.textContent.startsWith('orange since'))", 90);
    await sleep(hold);
    await open('panel');
    await waitFor('paused (T+06:00)', `${state} === 'paused'`, 90);
    await tour('methane-orange');
    await click('Continue');

    // The simulator waits at T+08:00 for the safety officer.
    await approveAtGate('methane-withdrawal');

    // Methane over 1.0 %: the safety layer locks section-2 on its own; then a pause.
    await open('map');
    await waitFor('the gas lock on the map', "[...document.querySelectorAll('svg text')].some(t => t.textContent.trim() === 'flammable gas')", 120);
    await sleep(hold);
    await open('panel');
    await waitFor('paused (T+10:00)', `${state} === 'paused'`, 90);
    await tour('methane-lock');
    await click('Continue');

    // Methane drops below 0.5 %: the lock is released before the end.
    await open('map');
    await waitFor('the gas lock released', "![...document.querySelectorAll('svg text')].some(t => t.textContent.trim() === 'flammable gas')", 120);
    await sleep(hold);
}

let stopRecording;
try {
    const show = await newTab();
    const { send, evaluate } = show;
    const state = "document.querySelector('.sim-state')?.textContent.trim()";
    const waitFor = async (what, expression, seconds = 120) => {
        for (let t = 0; t < seconds * 10; t++) {
            if (await evaluate(expression).catch(() => false)) { log('ok', what); return; }
            await sleep(100);
        }

        throw new Error(`timed out waiting for: ${what}`);
    };
    const open = async path => { await send('Page.navigate', { url: `${web}/${path}` }); await sleep(1500); };
    const click = async text => {
        const clicked = await evaluate(`(() => { const b = [...document.querySelectorAll('button')].find(b => b.textContent.trim() === ${JSON.stringify(text)} && !b.disabled); if (b) b.click(); return !!b; })()`);
        if (!clicked) throw new Error(`no enabled button "${text}"`);
    };
    const shot = async label => {
        const s = await send('Page.captureScreenshot', { format: 'png' });
        await writeFile(join(shots, `${label}.png`), Buffer.from(s.data, 'base64'));
    };
    const pages = [['map', 'map'], ['inbox', 'inbox'], ['feed', ''], ['panel', 'panel']];
    // At a pause: show each page for the narration time (or just take screenshots), ending on the panel.
    const tour = async act => {
        for (const [name, path] of pages) {
            await open(path);
            await sleep(hold);
            if (shots) await shot(`${act}-${name}`);
        }

        log('shown', act);
    };
    // At a safety officer's gate: the inbox badge in the navigation lights up; approve the awaited item.
    const approveAtGate = async label => {
        await open('map');
        await waitFor('the inbox gate', "!!document.querySelector('.nav-badge.waiting')", 120);
        await sleep(hold);
        await open('inbox');
        await waitFor('the awaited item', "!!document.querySelector('.inbox-item.awaited button.approve')", 30);
        await sleep(hold);
        if (shots) await shot(`${label}-inbox`);
        await evaluate("document.querySelector('.inbox-item.awaited button.approve').click(); true");
        await waitFor('approved', "document.querySelectorAll('.decided .state-approved').length > 0", 30);
        await sleep(hold / 2);
    };

    if (shots) await mkdir(shots, { recursive: true });
    if (record) stopRecording = await startRecording(show);

    log(`scenario ${scenario}`);
    await open('panel');
    // A run left over from an earlier attempt (paused or waiting): abort it first.
    const startable = `[...document.querySelectorAll('button')].some(b => b.textContent.trim() === 'Start scenario' && !b.disabled)`;
    await sleep(500);
    if (!(await evaluate(startable)) && (await evaluate(`[...document.querySelectorAll('button')].some(b => b.textContent.trim() === 'Reset' && !b.disabled)`))) {
        log('a run is in progress: reset');
        await click('Reset');
    }

    await waitFor('the simulator is ready in panel mode', startable, 30);
    await sleep(hold / 2);
    await click('Start scenario');

    // The scenario's first crew shows up on the map at once; another crew means demo.sh started another scenario.
    await open('map');
    await waitFor('the first crews on the map', "/crew-[a-z]/.test(document.body.textContent)", 30);
    if (!(await evaluate(`document.body.textContent.includes(${JSON.stringify(plan.crew)})`))) {
        throw new Error(`the demo plays another scenario than ${scenario} (no ${plan.crew} on the map); start it with scripts/demo.sh start --scenario=${scenario}`);
    }

    await plan.show({ open, waitFor, click, evaluate, tour, approveAtGate, state });
    await open('panel');
    await waitFor('finished', `${state} === 'finished'`, 120);
    await sleep(2000);

    // The end: every rationale carries the model's text from the cache, rendered as "Rationale by <model>, prompt <version>".
    // The inbox shows the rationale of items still open; the feed shows all of them (expand every row).
    const authors = meta => `[...document.querySelectorAll('${meta}')].map(p => p.textContent).filter(t => t.startsWith('Rationale by ')).map(t => t.slice(13).split('. ')[0])`;
    await open('inbox');
    const inbox = await evaluate(authors('.inbox-item .meta'));
    log(`inbox (open items): ${inbox.join('; ') || '(none)'}`);
    await sleep(hold);
    await open('');
    await evaluate("[...document.querySelectorAll('tr.expandable')].forEach(r => r.click()); true");
    await sleep(1500);
    const feed = await evaluate(authors('.feed-details .meta'));
    log(`feed: ${feed.length} rationales; ${[...new Set(feed)].join('; ')}`);
    const prompts = new Set(feed.map(a => a.split('prompt ')[1]));
    if (feed.length < plan.rationales || prompts.size < plan.prompts) {
        failures.push(`expected at least ${plan.rationales} rationales from ${plan.prompts} prompts in the feed, found ${feed.length} from ${prompts.size}`);
    }

    if (!allowTemplate && [...inbox, ...feed].some(a => a.startsWith('template'))) failures.push(`some rationales are template text: the cache was incomplete (scripts/demo.sh check --scenario=${scenario})`);
    await sleep(hold);
    if (shots) for (const [name, path] of pages) { await open(path); await shot(`end-${name}`); }
    await open('map');
    await sleep(hold);

    if (stopRecording) await stopRecording(record);
    show.close();
} catch (e) {
    failures.push(e.message);
    if (stopRecording) await stopRecording(record).catch(() => {});
} finally {
    await cleanup();
}

if (failures.length > 0) {
    for (const f of failures) console.error(`[stage-run] FAILED: ${f}`);
    process.exit(1);
}

log(`stage run passed (${scenario})`);
