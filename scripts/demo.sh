#!/usr/bin/env bash
# Bahamut stage operation (increment 14): one command to start, check and stop the whole demo.
#
#   scripts/demo.sh start     NATS, safety layer, four agents, web UI, then the simulator in panel mode
#                             (--live-panel --live-inbox). Checks the rationale cache first and warns if incomplete.
#   scripts/demo.sh prerun    fills the rationale cache: one scripted run at normal pace with the model (and the hour after it), the agents
#                             wait for their model calls, then the preset answers of Ask (Bahamut.Web --fill-answers),
#                             then the cache check. Needs Ollama with the model; with --provider=foundry-local it first
#                             downloads the Foundry Local model if needed (Bahamut.Web --prepare-model, about 7 GB).
#   scripts/demo.sh check     the rationale cache check only, rationales and preset answers (exit code 0: complete,
#                             2: entries missing)
#   scripts/demo.sh status    which demo processes run, whether NATS and the web UI answer, and whether the model is there
#   scripts/demo.sh stop      stops the processes this script started (NATS keeps running; add --nats to stop it)
#
# Options for start: --no-llm (template text and template answers only), --no-build, --open (open the control room in the browser).
# Options for start, prerun and check: --scenario=<name> plays scenarios/<name>.yaml (default seismic-after-blast;
# the reserve scenario is methane-section-2). Each scenario needs its own prerun; both share the cache directory.
# Option for every command: --provider=ollama (default, model gemma4:26b) or --provider=foundry-local (model gemma-4-e2b-it,
# in-process with a shared host, decision 0023). Each model has its own cache entries, so each needs its own prerun.
# Environment: NATS_URL, BAHAMUT_RATIONALE_CACHE, Llm__Provider, Llm__Model, BAHAMUT_WEB_PORT (default 5080).
# Logs and process ids go to .demo/ in the repository root. Works with the macOS default bash 3.2.
set -euo pipefail

# Job control: background processes get their own process group and keep SIGINT. Without it, bash starts them with
# SIGINT ignored, .NET keeps that, and the hosts never run their Ctrl+C shutdown (agents waiting for model calls).
set -m

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STATE="$ROOT/.demo"
LOGS="$STATE/logs"
PIDS="$STATE/pids"
CONFIG=Debug
TFM=net10.0
WEB_PORT="${BAHAMUT_WEB_PORT:-5080}"
WEB_URL="http://localhost:$WEB_PORT"
SCENARIO_NAME="seismic-after-blast"
export BAHAMUT_RATIONALE_CACHE="${BAHAMUT_RATIONALE_CACHE:-$ROOT/rationale-cache}"
export NATS_URL="${NATS_URL:-nats://localhost:4222}"
PROVIDER="${Llm__Provider:-ollama}"
MODEL=""  # set by use_provider once the options are read
OLLAMA_URL="http://localhost:11434"

# Start order: safety layer, agents, web UI (before the simulator: the UI has no replay), simulator.
AGENTS="Bahamut.Agents.SafetyRisk Bahamut.Agents.FleetDispatch Bahamut.Agents.Maintenance Bahamut.Agents.ShiftPlanning"

say() { printf '\033[1m%s\033[0m %s\n' "[demo]" "$*"; }
warn() { printf '\033[1;33m%s\033[0m %s\n' "[demo] WARNING:" "$*" >&2; }
fail() { printf '\033[1;31m%s\033[0m %s\n' "[demo] ERROR:" "$*" >&2; exit 1; }

binary() { echo "$ROOT/src/$1/bin/$CONFIG/$TFM/$1"; }

alive() { kill -0 "$1" 2>/dev/null; }

# Our own processes only: one "<pid> <name>" line per process this script started.
our_pids() { [ -f "$PIDS" ] && cat "$PIDS" || true; }

running_count() {
    local n=0 pid name
    while read -r pid name; do
        [ -n "$pid" ] && alive "$pid" && n=$((n + 1))
    done < <(our_pids)
    echo "$n"
}

# Bahamut processes this script did not start (another stack on this machine joins the same bus).
foreign_processes() {
    local ours
    ours=" $(our_pids | awk '{print $1}' | tr '\n' ' ') "
    # The Foundry Local shared host runs from a host's build output but joins no bus (decision 0023); it exits on its own
    # a few seconds after its last client.
    ps -axo pid=,command= | grep -E "Bahamut\.(Safety\.Host|Agents\.|Simulator|Web)" | grep -v grep | grep -v foundry-local-host | while read -r pid cmd; do
        case "$ours" in *" $pid "*) ;; *) echo "$pid $cmd" ;; esac
    done || true
}

nats_monitor_up() { curl -fsS -m 2 "http://localhost:8222/healthz" >/dev/null 2>&1; }

web_up() { curl -fsS -m 2 -o /dev/null "$WEB_URL/panel" 2>/dev/null; }

# The provider and its default model; the hosts read both from the environment (Llm__Provider, Llm__Model).
use_provider() {
    case "$PROVIDER" in
        ollama) MODEL="${Llm__Model:-gemma4:26b}" ;;
        foundry-local) MODEL="${Llm__Model:-gemma-4-e2b-it}" ;;
        *) fail "unknown provider '$PROVIDER' (ollama or foundry-local)" ;;
    esac
    export Llm__Provider="$PROVIDER" Llm__Model="$MODEL"
}

# True if the model can answer: Ollama serves it, or Foundry Local has it downloaded (no download here).
model_available() {
    case "$PROVIDER" in
        ollama) curl -fsS -m 2 "$OLLAMA_URL/api/tags" 2>/dev/null | grep -q "\"name\":\"$MODEL\"" ;;
        foundry-local) [ -x "$(binary Bahamut.Web)" ] && (cd "$ROOT" && "$(binary Bahamut.Web)" --prepare-model --check-only >/dev/null 2>&1) ;;
    esac
}

# How to make the model available, for warnings.
model_hint() {
    case "$PROVIDER" in
        ollama) echo "Ollama does not answer with $MODEL on $OLLAMA_URL (ollama serve; ollama pull $MODEL)" ;;
        foundry-local) echo "the Foundry Local model $MODEL is not downloaded (scripts/demo.sh prerun --provider=foundry-local)" ;;
    esac
}

# Waits until a log file contains a line (a host prints it once it is subscribed), or the process died.
wait_for_log() {
    local pid="$1" log="$2" pattern="$3" seconds="${4:-30}" i=0
    while [ "$i" -lt $((seconds * 10)) ]; do
        grep -q -- "$pattern" "$log" 2>/dev/null && return 0
        alive "$pid" || { tail -n 20 "$log" >&2; fail "$(basename "$log" .log) exited during start-up (log: $log)"; }
        sleep 0.1
        i=$((i + 1))
    done
    tail -n 20 "$log" >&2
    fail "$(basename "$log" .log) did not report ready within ${seconds}s (log: $log)"
}

# Starts a built host in the background from the repository root (relative paths such as the scenario and the
# cache resolve there) with stdin from /dev/null, so it never waits for Enter. Prints the pid.
launch() {
    local name="$1"; shift
    local bin
    bin="$(binary "$name")"
    [ -x "$bin" ] || fail "$name is not built ($bin); run without --no-build"
    (cd "$ROOT" && exec "$bin" "$@" </dev/null >"$LOGS/$name.log" 2>&1) &
    local pid=$!
    echo "$pid $name" >>"$PIDS"
    echo "$pid"
}

# True if NATS asks for a user (increment 29: deploy/nats/nats.conf), i.e. it enforces the bus permissions.
nats_requires_auth() { curl -fsS -m 2 "http://localhost:8222/varz" 2>/dev/null | grep -q '"auth_required": *true'; }

# True if the compose NATS container started before deploy/nats/nats.conf last changed: NATS reads its config only at start,
# so it still enforces older permissions (increment 31 added the worker-data stream). False if NATS is not ours or unknown.
nats_older_than_config() {
    local id started conf_mtime started_epoch
    command -v docker >/dev/null || return 1
    id=$(cd "$ROOT" && docker compose ps -q nats 2>/dev/null) || return 1
    [ -n "$id" ] || return 1
    started=$(docker inspect -f '{{.State.StartedAt}}' "$id" 2>/dev/null) || return 1
    started="${started:0:19}"
    started_epoch=$(TZ=UTC date -j -f "%Y-%m-%dT%H:%M:%S" "$started" +%s 2>/dev/null || TZ=UTC date -d "${started}Z" +%s 2>/dev/null) || return 1
    conf_mtime=$(stat -c %Y "$ROOT/deploy/nats/nats.conf" 2>/dev/null || stat -f %m "$ROOT/deploy/nats/nats.conf" 2>/dev/null) || return 1
    [ "$started_epoch" -lt "$conf_mtime" ]
}

ensure_nats() {
    if nats_monitor_up; then
        nats_requires_auth || fail "NATS runs without the bus permissions (an older container?): scripts/demo.sh stop --nats, then start again"
        nats_older_than_config && fail "NATS runs an older deploy/nats/nats.conf (it reads it only at start): scripts/demo.sh stop --nats, then start again"
        say "NATS is up"
        return
    fi

    command -v docker >/dev/null || fail "docker is not installed and NATS does not answer on :8222"
    docker info >/dev/null 2>&1 || fail "Docker is not running (start Docker Desktop) and NATS does not answer on :8222"
    say "starting NATS (docker compose)"
    (cd "$ROOT" && docker compose up -d --wait nats >"$LOGS/nats.log" 2>&1) || { cat "$LOGS/nats.log" >&2; fail "NATS did not start (offline without the nats:2.11 image? pull it beforehand)"; }
    local i=0
    until nats_monitor_up; do
        [ "$i" -ge 100 ] && fail "NATS does not answer on :8222"
        sleep 0.1
        i=$((i + 1))
    done

    say "NATS is up"
}

build() {
    say "building ($CONFIG)"
    (cd "$ROOT" && dotnet build Bahamut.slnx -c "$CONFIG" -v q -nologo >"$LOGS/build.log" 2>&1) || { tail -n 30 "$LOGS/build.log" >&2; fail "build failed (log: $LOGS/build.log)"; }
}

# The cache check (decision 0007): derives the needed keys from a kernel run. Returns its exit code.
check_cache() {
    local code=0
    "$(binary Bahamut.Demo.Kernel)" "$SCENARIO_NAME" --check-cache "--cache=$BAHAMUT_RATIONALE_CACHE" "--model=$MODEL" || code=$?
    return "$code"
}

refuse_if_running() {
    [ "$(running_count)" -eq 0 ] || fail "the demo is already running (scripts/demo.sh status; stop it with scripts/demo.sh stop)"
    local foreign
    foreign="$(foreign_processes)"
    if [ -n "$foreign" ]; then
        printf '%s\n' "$foreign" >&2
        fail "other Bahamut processes run on this machine (above); they would join the same bus. Stop them first."
    fi

    if lsof -nP -iTCP:"$WEB_PORT" -sTCP:LISTEN >/dev/null 2>&1; then
        fail "port $WEB_PORT is in use (lsof -iTCP:$WEB_PORT -sTCP:LISTEN)"
    fi
}

# The scenario file for --scenario=<name>; fails for an unknown name.
scenario_file() {
    local file="scenarios/$SCENARIO_NAME.yaml"
    [ -f "$ROOT/$file" ] || fail "unknown scenario '$SCENARIO_NAME' (no $file)"
    echo "$file"
}

prepare() {
    mkdir -p "$LOGS"
    : >"$PIDS"
    rm -f "$LOGS"/*.log
}

start_backend() {
    local llm_flag="$1"
    local pid
    pid="$(launch Bahamut.Safety.Host)"
    wait_for_log "$pid" "$LOGS/Bahamut.Safety.Host.log" "checking"
    for agent in $AGENTS; do
        pid="$(launch "$agent" $llm_flag)"
        wait_for_log "$pid" "$LOGS/$agent.log" "listening on"
    done

    say "safety layer and four agents are listening"
}

cmd_start() {
    local no_llm="" no_build="" open_browser=""
    for arg in "$@"; do
        case "$arg" in
            --no-llm) no_llm="--no-llm" ;;
            --no-build) no_build=1 ;;
            --open) open_browser=1 ;;
            --scenario=*) SCENARIO_NAME="${arg#--scenario=}" ;;
            *) fail "unknown option for start: $arg" ;;
        esac
    done

    local started=$SECONDS scenario
    scenario="$(scenario_file)"
    refuse_if_running
    prepare
    ensure_nats
    [ -n "$no_build" ] || build

    local cache_ok=1
    if [ -z "$no_llm" ]; then
        say "checking the rationale cache"
        check_cache || cache_ok=0
        if [ "$cache_ok" -eq 0 ]; then
            if model_available; then
                warn "the rationale cache is incomplete: those rationales show the template text in this run (the model fills the cache in the background). Run scripts/demo.sh prerun before the show."
            else
                warn "the rationale cache is incomplete and $(model_hint): those rationales show the template text. Run scripts/demo.sh prerun before the show."
            fi
        fi
    fi

    start_backend "$no_llm"

    local pid
    # Development: static web assets come from the build output (decision 0006); the content root is the project.
    # --no-llm also makes Ask answer with the template (increment 27).
    pid="$(launch Bahamut.Web --urls "$WEB_URL" --environment Development --contentRoot "$ROOT/src/Bahamut.Web" $no_llm)"
    local i=0
    until web_up; do
        alive "$pid" || { tail -n 20 "$LOGS/Bahamut.Web.log" >&2; fail "the web UI exited during start-up (log: $LOGS/Bahamut.Web.log)"; }
        [ "$i" -ge 600 ] && fail "the web UI does not answer on $WEB_URL"
        sleep 0.1
        i=$((i + 1))
    done

    wait_for_log "$pid" "$LOGS/Bahamut.Web.log" "Feed listening on" 30
    say "web UI on $WEB_URL"

    pid="$(launch Bahamut.Simulator "$scenario" --live-panel --live-inbox)"
    wait_for_log "$pid" "$LOGS/Bahamut.Simulator.log" "Panel mode: waiting"

    say "demo ready in $((SECONDS - started))s ($SCENARIO_NAME): control room $WEB_URL/, log $WEB_URL/log"
    [ "$cache_ok" -eq 1 ] || warn "reminder: the rationale cache is incomplete (see above)"
    [ -z "$no_llm" ] || warn "--no-llm: every rationale is template text"
    [ -z "$open_browser" ] || open "$WEB_URL/"
}

cmd_prerun() {
    local no_build=""
    for arg in "$@"; do
        case "$arg" in
            --no-build) no_build=1 ;;
            --scenario=*) SCENARIO_NAME="${arg#--scenario=}" ;;
            *) fail "unknown option for prerun: $arg" ;;
        esac
    done

    local scenario
    scenario="$(scenario_file)"
    refuse_if_running
    prepare
    [ "$PROVIDER" = foundry-local ] || model_available || fail "$(model_hint)"
    ensure_nats
    [ -n "$no_build" ] || build
    if [ "$PROVIDER" = foundry-local ]; then
        # Downloads the model unless it is cached, loads it and asks it one question (decision 0023).
        say "preparing the Foundry Local model $MODEL"
        (cd "$ROOT" && "$(binary Bahamut.Web)" --prepare-model) || fail "the Foundry Local model $MODEL is not ready (above)"
    fi

    start_backend ""

    # A scripted run at normal pace (not --fast, which outruns the agents); --no-pause because nobody presses
    # Enter; --run-on lets the clock run an hour past the script, as the cache check's kernel run does (increment 25).
    # The scripted run exits after that hour.
    say "playing $SCENARIO_NAME once with the model (about three minutes)"
    local pid
    pid="$(launch Bahamut.Simulator "$scenario" --no-pause --run-on)"
    while alive "$pid"; do sleep 0.5; done
    wait "$pid" 2>/dev/null || true

    # Ctrl+C makes each agent wait for its pending model calls (Llm:ShutdownTimeoutSeconds) and log what it could not write.
    say "scenario done; letting the agents finish their model calls"
    stop_ours
    grep -h "not written\|not cached\|Failed\|failed" "$LOGS"/Bahamut.Agents.*.log 2>/dev/null || true

    # The preset answers of Ask (increment 27): their keys follow the rationale texts just cached, so they come second.
    say "writing the preset answers of Ask with the model"
    (cd "$ROOT" && "$(binary Bahamut.Web)" --fill-answers "--scenario=$SCENARIO_NAME") || warn "some preset answers are not cached (above): they show the template answer on stage"

    say "checking the rationale cache"
    check_cache
}

# SIGINT to every process we started, newest first (simulator before the hosts), then wait; SIGKILL after the
# agents' shutdown timeout. Never touches processes we did not start.
stop_ours() {
    local lines pid name
    lines="$(our_pids)"
    [ -n "$lines" ] || return 0
    echo "$lines" | tail -r | while read -r pid name; do
        if alive "$pid"; then
            say "stopping $name ($pid)"
            kill -INT "$pid" 2>/dev/null || true
            # The simulator and the web UI must be gone before the agents stop, so no new work reaches them.
            case "$name" in Bahamut.Simulator | Bahamut.Web) wait_gone "$pid" 15 || true ;; esac
        fi
    done

    echo "$lines" | while read -r pid name; do
        wait_gone "$pid" 130 || { warn "$name ($pid) did not stop; killing it"; kill -KILL "$pid" 2>/dev/null || true; }
    done

    : >"$PIDS"
}

wait_gone() {
    local pid="$1" seconds="$2" i=0
    while alive "$pid"; do
        [ "$i" -ge $((seconds * 10)) ] && return 1
        sleep 0.1
        i=$((i + 1))
    done

    return 0
}

cmd_stop() {
    stop_ours
    if [ "${1:-}" = "--nats" ]; then
        say "stopping NATS"
        (cd "$ROOT" && docker compose stop nats)
    fi

    say "stopped"
}

cmd_status() {
    local pid name
    while read -r pid name; do
        [ -n "$pid" ] || continue
        if alive "$pid"; then echo "  running  $name ($pid)"; else echo "  STOPPED  $name ($pid, log: $LOGS/$name.log)"; fi
    done < <(our_pids)

    [ -n "$(our_pids)" ] || echo "  no demo processes started by this script"
    local foreign
    foreign="$(foreign_processes)"
    [ -z "$foreign" ] || { echo "  other Bahamut processes:"; printf '    %s\n' "$foreign"; }
    nats_monitor_up && echo "  NATS     up" || echo "  NATS     down"
    ! pgrep -f foundry-local-host >/dev/null 2>&1 || echo "  Foundry Local shared host running (exits a few seconds after its last client)"
    web_up && echo "  web UI   $WEB_URL" || echo "  web UI   down"
    model_available && echo "  model    $PROVIDER $MODEL available" || echo "  model    $PROVIDER $MODEL not available (fine for the show when the cache is complete)"
}

mkdir -p "$LOGS"

# --provider=<name> applies to every command; take it out before the commands read their options.
args=()
for arg in "$@"; do
    case "$arg" in
        --provider=*) PROVIDER="${arg#--provider=}" ;;
        *) args+=("$arg") ;;
    esac
done
set -- ${args[@]+"${args[@]}"}
use_provider

case "${1:-}" in
    start) shift; cmd_start "$@" ;;
    prerun) shift; cmd_prerun "$@" ;;
    check)
        shift
        for arg in "$@"; do
            case "$arg" in
                --scenario=*) SCENARIO_NAME="${arg#--scenario=}" ;;
                *) fail "unknown option for check: $arg" ;;
            esac
        done

        scenario_file >/dev/null
        [ -x "$(binary Bahamut.Demo.Kernel)" ] || build
        check_cache
        ;;
    status) cmd_status ;;
    stop) shift; cmd_stop "$@" ;;
    *) sed -n '2,18p' "$0" | sed 's/^# \{0,1\}//'; exit 64 ;;
esac
