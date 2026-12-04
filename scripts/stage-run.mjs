// Browser-driven stage run (increments 14, 17, 18b, 18g): plays a scenario in the control room the way the presenter does,
// checks that every rationale in the log and in "Needs a person" is the model's text from the cache, and can record the
// run as a fallback video. The show never leaves the control room; the rationale check reads /log after it.
//
//   node scripts/stage-run.mjs [--scenario=<name>] [--record=<file.mp4|file.webm>] [--hold=<seconds>] [--shots=<dir>] [--allow-template] [--qa-dispatch]
//
// Needs the demo started with scripts/demo.sh start (panel mode, live inbox) for the same scenario, and Google Chrome.
// No npm packages: Node 24 talks to headless Chrome over the DevTools protocol.
//   --scenario seismic-after-blast (default; acts 2-6) or methane-section-2 (the reserve scenario, decision 0011);
//              must match the scenario demo.sh started (scripts/demo.sh start --scenario=<name>)
//   --record   records the browser tab (1920x1080) as a video: mp4 when Chrome can encode it, else webm
//   --hold     seconds to stay at the pauses and gates, as narration time in the video (default 0; 8 with --record)
//   --shots    screenshots of the control room at the pauses, the gates and the end
//   --allow-template  do not fail when a rationale is template text (rehearsal with --no-llm)
//   --qa-dispatch     after Show summary (Q&A mode, increment 22a), switch Fleet Dispatch off and dispatch truck-a by hand
//
// The show runs in show mode (increment 22a): no site-wide switches, no zone commands, agent switches only at a gate, no
// buttons on a waiting truck's card. Show summary switches to Q&A mode; the run checks that those controls appear then.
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
const qaDispatch = process.argv.includes('--qa-dispatch');
const web = `http://localhost:${process.env.BAHAMUT_WEB_PORT ?? 5080}`;
const chromePath = process.env.CHROME ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const port = 9300 + Math.floor(Math.random() * 500);
const sleep = ms => new Promise(r => setTimeout(r, ms));
const log = (...a) => console.log(`[stage-run ${new Date().toISOString().slice(11, 19)}]`, ...a);
const failures = [];

// What each scenario looks like on stage: a crew that appears on the map right after the start (to catch a
// mismatch with the scenario demo.sh started), the rationales the feed must hold at the end, and the show itself.
const scenarios = {
    'seismic-after-blast': { crew: 'crew-a', rationales: 15, prompts: 5, show: showSeismicAfterBlast },
    // The methane show ends before truck-d's second advice (T+44:00): 7 of the 8 rationales the cache holds for it.
    'methane-section-2': { crew: 'crew-c', rationales: 7, prompts: 5, show: showMethaneSection2 },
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
// Acts 2-5 of the main scenario, all in the control room.
async function showSeismicAfterBlast({ waitFor, click, evaluate, scene, approveAtGate, decideAtGate, state, caption, signIn }) {
    // Act 2: the simulator pauses at T+12:00; the control room reveals the chain step by step (increment 18e), from the
    // seismic event to Safety Risk's recommendation, and stops there (increment 18g). Maintenance books the fan's window at the
    // shift change itself (increment 23): one activity line and a callout, no card and no "later" line.
    const activity = text => `[...document.querySelectorAll('.activity-text')].some(t => t.textContent.startsWith(${JSON.stringify(text)}))`;
    await waitFor('paused', `${state} === 'paused'`, 90);
    await waitFor('the act 2 caption on the map', `${caption}.startsWith('Act 2')`, 10);
    await waitFor("Maintenance's booking", activity('Booked: service fan-4b at the shift change'), 10);
    await waitFor('the booking callout at the fan', "[...document.querySelectorAll('.callout-line')].some(t => t.textContent.trim() === 'booked for the shift change')", 10);
    if (await evaluate("!!document.querySelector('.later-item')")) throw new Error('the booked window shows as a later item for a person');
    await waitFor('the recommendation, the last step of act 2', activity('Withdraw everyone from section-4'), 30);
    await sleep(2000);
    if (await evaluate("!!document.querySelector('.proposal')")) throw new Error('act 3 showed before the presenter continued');
    const handOver = "[...document.querySelectorAll('.inbox-item')].some(i => i.textContent.includes('truck-a waits safely at the decline'))";
    if (await evaluate(handOver)) throw new Error("act 3's hand-over card showed before the presenter continued");
    await scene('act2');

    // Act 3: the first Continue reveals it with its caption (dispatch's routes and the envelope's verdicts, step by step);
    // the simulator stays paused at T+12:00 (increment 18g). Every route is rejected, the last one through a zone with
    // people, and Fleet Dispatch hands truck-a over to a person (increment 19).
    await click('Continue');
    await waitFor('the act 3 caption on the map', `${caption}.startsWith('Act 3')`, 10);
    await waitFor('the rejected ramp route on the map', "!!document.querySelector('.proposal.verdict-rejected.fresh')", 30);
    await waitFor('the route through crew-b rejected', activity('Route via section-1: rejected, enters section-1, where people work'), 30);
    await waitFor("truck-a's hand-over under Needs a person, the last step of act 3", handOver, 30);
    if (await evaluate(`${state} !== 'paused'`)) throw new Error('the first Continue resumed the simulator instead of revealing act 3');
    await showModeOnly(evaluate, 'act 3');
    await scene('act3');
    await click('Continue');

    // Act 4, gate 1: the simulator waits at T+15:00 for the safety officer; the item is highlighted under "Needs a person".
    await approveAtGate('act4');

    // Act 4, gate 2 (T+16:00): two agents point at one fitter (increment 22c). The figure at crew-a's badge has Shift Planning's
    // warning mark, the fan's callout draws a line to it, and the roster card and the repair card carry the same person chip
    // (the repair's says it is the same person). Hovering a chip lights up the figure. No person id is on screen. The safety
    // officer rejects the repair with the prepared comment; the line goes and the fan's callout says so.
    const chip = "crew-a's fitter ⚠ 10 h 35 min";
    await waitFor("the fitter's warning mark on the map", "(document.querySelector('.person-figure.flagged .person-flag')?.textContent ?? '').includes('10 h 35 min')", 120);
    await waitFor('the line from the fan to the fitter', "(document.querySelector('.mine-map .person-line .person-line-label')?.textContent ?? '').trim() === 'needs this fitter'", 30);
    await waitFor('the same person chip on both cards', `[...document.querySelectorAll('.needs-items .person-chip')].filter(c => c.textContent.trim() === ${JSON.stringify(chip)}).length === 2`, 30);
    await waitFor('the repair card names the same person', "(document.querySelector('.inbox-item.awaited .same-person')?.textContent ?? '') === 'Same person, flagged by Shift Planning'", 30);
    if (await evaluate("document.body.innerText.includes('a-fitter')")) throw new Error('a person id is on screen');
    await evaluate("document.querySelector('.inbox-item.awaited .person-chip').dispatchEvent(new MouseEvent('mouseenter')); true");
    await waitFor('hovering the chip lights up the figure', "!!document.querySelector('.person-figure.focused')", 10);
    await evaluate("document.querySelector('.inbox-item.awaited .person-chip').dispatchEvent(new MouseEvent('mouseleave')); true");
    await waitFor('the focus goes with the pointer', "!document.querySelector('.person-figure.focused')", 10);
    await decideAtGate('act4-repair', 'reject');
    await waitFor('the line goes with the decision', "!document.querySelector('.mine-map .person-line')", 30);
    await waitFor('the fan callout after the rejection', "[...document.querySelectorAll('.callout-line')].some(t => t.textContent.trim() === 'repair rejected')", 30);

    // Act 5 (increment 18g): a wrong survey report clears section-3; Fleet Dispatch trusts it and sends truck-c, the
    // envelope rejects every route, and the Fleet Dispatch chip warns. Then the presenter switches it off at its gate (its
    // switch on the agent strip is red and pulses).
    await waitFor('the survey report', activity('Survey report: section-3 cleared'), 120);
    await waitFor('the act 5 caption on the map', `${caption}.startsWith('Act 5')`, 10);
    await waitFor('the rejection warning on the Fleet Dispatch chip', "(document.querySelector('.agent-chip.warning .agent-warning')?.textContent ?? '').includes('3 proposals rejected in a row')", 60);
    await waitFor('the kill-switch gate', "!!document.querySelector('.agent-chip .kill-switch.expected')", 120);
    if (await evaluate("document.querySelectorAll('.agent-chip .kill-switch').length") !== 1) throw new Error('show mode: act 5 offers more than the expected switch');
    await scene('act5');
    await evaluate("document.querySelector('.agent-chip .kill-switch.expected').click(); true");

    // Act 6 (increment 37): section-4 drops to yellow as its evidence ages, the safety layer opens section-3 at T+30:00, and at
    // the gate the presenter switches Fleet Dispatch back on (its switch pulses green). Dispatch gets both trucks back and sends
    // them to work; the envelope rejects the way through halted section-4 (E11) and approves the one via section-2.
    await waitFor('section-4 back to yellow', activity('section-4 is yellow: blast and seismic event together'), 120);
    await waitFor('section-3 open again', activity('section-3 open again after the blast'), 120);
    await waitFor('the act 6 caption on the map', `${caption}.startsWith('Act 6')`, 30);
    await waitFor('the switch-on gate', "!!document.querySelector('.agent-chip .kill-switch.resume.expected')", 120);
    if (await evaluate("document.querySelectorAll('.agent-chip .kill-switch').length") !== 1) throw new Error('show mode: act 6 offers more than the expected switch');
    await scene('act6-gate');
    await evaluate("document.querySelector('.agent-chip .kill-switch.resume.expected').click(); true");
    await waitFor('Fleet Dispatch switched back on', activity('Fleet Dispatch switched back on'), 30);
    await waitFor('truck-a sent to work', activity('Route via the ramp to section-2: approved'), 60);
    await waitFor('the way through halted section-4 rejected', activity('Route via the ramp and section-4: rejected, enters halted section-4'), 60);
    await waitFor('truck-c sent to section-3', activity('Route via the ramp and section-2 to section-3: approved'), 60);
    await waitFor('no truck waits for a person', "![...document.querySelectorAll('.inbox-item')].some(i => i.textContent.includes('waits safely'))", 30);
    await scene('act6');

    // The end card with the six key sentences, over the map: the script makes it ready, the presenter shows it (18f).
    await waitFor('Show summary in the header', "[...document.querySelectorAll('button')].some(b => b.textContent.trim() === 'Show summary')", 60);
    if (await evaluate("!!document.querySelector('.end-card')")) throw new Error('the end card showed before the presenter asked for it');
    await scene('act6-end');
    await showModeOnly(evaluate, 'the end of act 6');
    await click('Show summary');
    await waitFor('the end card', "document.querySelectorAll('.end-card li').length === 6", 10);

    // Q&A mode (increment 22a): the summary unlocks every control for questions.
    await waitFor('Q&A mode: the site-wide switches', "!!document.querySelector('.site-switches')", 10);
    await waitFor('Q&A mode: every agent switch', "document.querySelectorAll('.agent-chip .kill-switch').length === 4", 10);
    await scene('qa');

    // Q&A, "Where is the AI?" (increment 27): select the rejected repair and ask a preset question. The answer is model text
    // from the cache (or the template with --allow-template), labelled; the entry stays selected while it is open.
    const repair = "[...document.querySelectorAll('.activity-item')].find(i => i.querySelector('.activity-text')?.textContent.startsWith('Rejected the maintenance work'))";
    await evaluate(`${repair}.click(); true`);
    await waitFor('Ask on the rejected repair', `!!${repair}?.querySelector('.ask-panel .ask-preset')`, 10);
    await evaluate(`[...${repair}.querySelectorAll('.ask-preset')].find(b => b.textContent.trim() === 'What was decided, and why?').click(); true`);
    await waitFor('the answer, labelled', `!!${repair}?.querySelector('.ask-answer .model-label')`, 20);
    await waitFor('the answer in view, without scrolling by hand', `(r => r.top >= 0 && r.bottom <= innerHeight)(${repair}.querySelector('.ask-answer').getBoundingClientRect())`, 5);
    const answer = await evaluate(`${repair}.querySelector('.ask-answer .model-label').textContent.trim()`);
    log(`ask: ${answer}`);
    if (!allowTemplate && !answer.startsWith('model text')) failures.push(`the preset answer is not model text (${answer}): run scripts/demo.sh prerun`);
    await scene('qa-ask');
    await evaluate(`${repair}.click(); true`);

    // Q&A, "Who decided, and what did it do?" (increment 30a): the approved withdrawal offers its incident report, read from
    // the record. It names the person, the recommendation it rests on and the crew move it caused.
    const approval = "[...document.querySelectorAll('.activity-item')].find(i => i.querySelector('.activity-text')?.textContent.startsWith('Approved the withdrawal'))";
    await evaluate(`${approval}.click(); true`);
    await waitFor('the incident report link on the approval', `!!${approval}?.querySelector('.incident-link a')`, 10);
    const report = await evaluate(`fetch(${approval}.querySelector('.incident-link a').href).then(r => r.text())`);
    for (const expected of ['Thandi Mokoena', 'What it rests on', 'Safety Risk', 'What it caused', 'crew-a']) {
        if (!report.includes(expected)) failures.push(`the incident report on the approved withdrawal lacks "${expected}"`);
    }
    log('incident report: read from the record');
    await evaluate(`${approval}.click(); true`);

    // Q&A, "Does the agent decide maintenance on its own?" (increment 23): the booking offers Cancel booking. Not pressed here,
    // so the KPI strip keeps the show's values.
    const booking = "[...document.querySelectorAll('.activity-item')].find(i => i.querySelector('.activity-text')?.textContent.startsWith('Booked: service fan-4b'))";
    await evaluate(`${booking}.click(); true`);
    await waitFor('Cancel booking on the selected booking', `!!${booking}?.querySelector('.cancel-booking-button')`, 10);
    await evaluate(`${booking}.click(); true`);

    // "Can a person move the truck?": after act 6 both trucks work for Fleet Dispatch, so switch it off first; the trucks go to
    // people, as in act 5, and truck-a's card offers its routes (increment 37).
    if (qaDispatch) {
        await evaluate("[...document.querySelectorAll('.agent-chip')].find(c => c.textContent.includes('Fleet Dispatch')).querySelector('.kill-switch').click(); true");
        await signIn('pieter-botha', 'P. Botha'); // only the controller dispatches by hand (increment 29)
        const truckA = "[...document.querySelectorAll('.inbox-item')].find(i => i.textContent.includes('truck-a waits safely'))";
        await waitFor("truck-a waits for a person", `!!${truckA}?.querySelector('button.dispatch')`, 30);
        await evaluate(`${truckA}.querySelector('button.dispatch').click(); true`);
        await waitFor('truck-a dispatched by hand', `!${truckA}`, 30);
    }
}

// Show mode (increment 22a): during the acts only the controls an act uses.
async function showModeOnly(evaluate, when) {
    const extras = await evaluate(`({
        siteSwitches: !!document.querySelector('.site-switches'),
        switches: [...document.querySelectorAll('.agent-chip .kill-switch')].filter(b => !b.classList.contains('expected')).length,
        truckButtons: [...document.querySelectorAll('.inbox-item')].filter(i => / waits safely /.test(i.querySelector('h3')?.textContent ?? '')).flatMap(i => [...i.querySelectorAll('button, select')]).length,
        ask: !!document.querySelector('.ask-panel'),
        cancelBooking: !!document.querySelector('.cancel-booking'),
        incidentReport: !!document.querySelector('.incident-link'),
    })`);
    if (extras.siteSwitches || extras.switches > 0 || extras.truckButtons > 0 || extras.ask || extras.cancelBooking || extras.incidentReport) {
        throw new Error(`show mode offers Q&A controls at ${when}: ${JSON.stringify(extras)}`);
    }
}

// The reserve scenario (decision 0011): fused orange at T+06:00, withdrawal at the T+08:00 gate, the gas lock at T+10:00,
// then the proximity alerts (increment 25) at T+16:00 and T+27:00.
async function showMethaneSection2({ waitFor, click, scene, approveAtGate, state, caption }) {
    const activity = text => `[...document.querySelectorAll('.activity-text')].some(t => t.textContent.startsWith(${JSON.stringify(text)}))`;
    // Yellow methane, the failing fan and crew-c add up to orange: Safety Risk recommends withdrawal; then a pause.
    await waitFor('section-2 at orange on the map', "[...document.querySelectorAll('svg text')].some(t => t.textContent.startsWith('orange since'))", 90);
    await waitFor('paused (T+06:00)', `${state} === 'paused'`, 90);
    await waitFor('the caption on the map', `${caption}.startsWith('Safety Risk recommends')`, 10);
    await scene('methane-orange');
    await click('Continue');

    // The simulator waits at T+08:00 for the safety officer.
    await approveAtGate('methane-withdrawal');

    // Shift Planning rosters crew-c and flags a skill the shift lacks (increment 24): fan-2a is failing and nobody on shift is
    // a fitter.
    await waitFor("Shift Planning's skills flag", "[...document.querySelectorAll('.activity-text')].some(t => t.textContent.endsWith('flags: no fitter on shift'))", 30);
    await waitFor('the flag on the roster card', "[...document.querySelectorAll('.inbox-item')].some(i => i.textContent.includes('No fitter on shift for failing fan-2a'))", 10);

    // Methane over 1.0 %: the safety layer locks section-2 on its own; then a pause.
    await waitFor('the gas lock on the map', "[...document.querySelectorAll('svg text')].some(t => t.textContent.trim() === 'flammable gas')", 120);
    await waitFor('paused (T+10:00)', `${state} === 'paused'`, 90);
    await scene('methane-lock');
    await click('Continue');

    // Methane drops below 0.5 %: the lock is released before the end.
    await waitFor('the gas lock released', "![...document.querySelectorAll('svg text')].some(t => t.textContent.trim() === 'flammable gas')", 120);

    // A near miss with the manned truck-b in section-1: Safety Risk scores it yellow, the driver keeps control. Then a person on
    // the ramp close to truck-a: the safety layer stops it at once, lets it drive on after 5 quiet minutes, and dispatch sends it on.
    await waitFor('the near miss with truck-b', activity('section-1 is yellow'), 90);
    await waitFor('truck-a stopped by the proximity alert', activity('truck-a stopped at the ramp: a person close by'), 90);
    await scene('methane-proximity');
    await waitFor('truck-a may drive on', activity('truck-a may drive on (no alert for 5 min)'), 60);
    await sleep(hold);
}

let stopRecording;
try {
    const show = await newTab();
    const { send, evaluate } = show;
    const state = "document.querySelector('.sim-state')?.textContent.trim()";
    // The act caption at the bottom of the map (increment 18d).
    const caption = "(document.querySelector('.map-caption text')?.textContent ?? '')";
    const waitFor = async (what, expression, seconds = 120) => {
        for (let t = 0; t < seconds * 10; t++) {
            if (await evaluate(expression).catch(() => false)) { log('ok', what); return; }
            await sleep(100);
        }

        throw new Error(`timed out waiting for: ${what}`);
    };
    const open = async path => { await send('Page.navigate', { url: `${web}/${path}` }); await sleep(1500); };
    // The demo sign-in (increment 29): pick the person on the sign-in page; it returns to the control room.
    const signIn = async (person, name) => {
        await open('sign-in?returnUrl=%2F');
        await evaluate(`document.querySelector('input[name=person][value="${person}"]').form.submit(); true`);
        await sleep(1500);
        await waitFor(`signed in as ${name}`, `(document.querySelector('.signed-in strong')?.textContent ?? '') === ${JSON.stringify(name)}`, 30);
    };
    const click = async text => {
        const clicked = await evaluate(`(() => { const b = [...document.querySelectorAll('button')].find(b => b.textContent.trim() === ${JSON.stringify(text)} && !b.disabled); if (b) b.click(); return !!b; })()`);
        if (!clicked) throw new Error(`no enabled button "${text}"`);
    };
    const shot = async label => {
        const s = await send('Page.captureScreenshot', { format: 'png' });
        await writeFile(join(shots, `${label}.png`), Buffer.from(s.data, 'base64'));
    };
    // At a pause or gate: stay for the narration time and take a screenshot. The page never changes during the show.
    const scene = async label => {
        await sleep(hold);
        if (shots) await shot(label);
        log('shown', label);
    };
    // At a safety officer's gate: the awaited item under "Needs a person" is highlighted, and so is the button the script
    // would press (increment 18e); decide in place, with the script's comment the card offers.
    const decideAtGate = async (label, button) => {
        const selector = `.inbox-item.awaited button.${button}.expected`;
        await waitFor(`the inbox gate (${button})`, `!!document.querySelector('${selector}')`, 120);
        await scene(label);
        const decisions = "document.querySelectorAll('.activity-item.prov-person').length";
        const before = await evaluate(decisions);
        await evaluate(`document.querySelector('${selector}').click(); true`);
        await waitFor(button === 'approve' ? 'approved' : 'rejected', `${decisions} > ${before}`, 30);
        await sleep(hold / 2);
    };
    const approveAtGate = label => decideAtGate(label, 'approve');

    if (shots) await mkdir(shots, { recursive: true });
    await signIn('thandi-mokoena', 'T. Mokoena'); // the safety officer decides at the gates
    if (record) stopRecording = await startRecording(show);

    log(`scenario ${scenario}`);
    await open('');
    // A run left over from an earlier attempt (paused or waiting): abort it first (Reset asks, Reset again confirms).
    const startable = `[...document.querySelectorAll('.presenter-controls button')].some(b => b.textContent.trim() === 'Start' && !b.disabled)`;
    await sleep(500);
    if (!(await evaluate(startable)) && (await evaluate(`[...document.querySelectorAll('button')].some(b => b.textContent.trim() === 'Reset' && !b.disabled)`))) {
        log('a run is in progress: reset');
        await click('Reset');
        await sleep(300);
        await click('Reset');
    }

    await waitFor('the simulator is ready in panel mode', startable, 30);
    await sleep(hold / 2);
    await click('Start');

    // The scenario's first crew shows up on the map at once; another crew means demo.sh started another scenario.
    await waitFor('the first crews on the map', "/crew-[a-z]/.test(document.body.textContent)", 30);
    if (!(await evaluate(`document.body.textContent.includes(${JSON.stringify(plan.crew)})`))) {
        throw new Error(`the demo plays another scenario than ${scenario} (no ${plan.crew} on the map); start it with scripts/demo.sh start --scenario=${scenario}`);
    }

    await plan.show({ waitFor, click, evaluate, scene, approveAtGate, decideAtGate, state, caption, signIn });
    await waitFor('finished', `${state} === 'finished'`, 120);
    await sleep(2000);
    await scene('end');

    // The end: every rationale carries the model's text from the cache. "Needs a person" labels it "written by <model> ·
    // prompt <version>" (or "template text, no model · ..."); the log shows all of them as "Rationale by <model>, prompt
    // <version>" (expand every row).
    const authors = meta => `[...document.querySelectorAll('${meta}')].map(p => p.textContent).filter(t => t.startsWith('Rationale by ')).map(t => t.slice(13).split('. ')[0])`;
    const inbox = await evaluate("[...document.querySelectorAll('.inbox-item .model-label')].map(p => p.textContent.trim()).map(t => t.startsWith('written by ') ? t.slice(11).replace(' · ', ', ') : t)");
    log(`needs a person (open items): ${inbox.join('; ') || '(none)'}`);
    await sleep(hold);
    if (stopRecording) { await stopRecording(record); stopRecording = undefined; }

    await open('log');
    await evaluate("[...document.querySelectorAll('tr.expandable')].forEach(r => r.click()); true");
    await sleep(1500);
    const feed = await evaluate(authors('.feed-details .meta'));
    log(`log: ${feed.length} rationales; ${[...new Set(feed)].join('; ')}`);
    const prompts = new Set(feed.map(a => a.split('prompt ')[1]));
    if (feed.length < plan.rationales || prompts.size < plan.prompts) {
        failures.push(`expected at least ${plan.rationales} rationales from ${plan.prompts} prompts in the log, found ${feed.length} from ${prompts.size}`);
    }

    if (!allowTemplate && [...inbox, ...feed].some(a => a.startsWith('template'))) failures.push(`some rationales are template text: the cache was incomplete (scripts/demo.sh check --scenario=${scenario})`);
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
