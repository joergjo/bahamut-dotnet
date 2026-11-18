# Bahamut – Agentic Mine Safety Demo

[![CI](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml)

Grundgerüst für die Demo „Agentische KI in der Platinmine“ (Management-Fassung, Akte 2–5).
.NET 10, NATS JetStream als Bus, lokales LLM (gemma4:26b über Ollama) nur für Begründungstexte.

## Leitprinzipien im Code

- **Agenten sind reine Funktionen:** `IAgent<TState>.Decide(state, event) → (state, outputs)`. Keine Systemzeit, kein Zufall, kein I/O.
- **Simulierte Uhr:** Alle Zeiten sind `SimTimeMs` relativ zu T+0. Echte Zeit bestimmt nur das Tempo des Simulators. Ein Tick pro simulierter Minute (`bahamut.sim.tick`, ins Szenario kompiliert) lässt Trucks pünktlich ankommen und Sperren pünktlich aufheben; der Kernel spielt dieselben Ticks (Entscheidung 0013).
- **LLM erklärt, entscheidet nie:** Nach der Entscheidung holt der Host die Begründung aus einem Cache, geschlüsselt nach Modell, Prompt-Version und `InputHash`. Fehlt der Eintrag, veröffentlicht der Agent sofort mit einem deterministischen Template-Text, und ein Microsoft-Agent-Framework-Agent (zustandslos, keine Tools, Temperatur 0, fester Seed, Reasoning aus) schreibt den Text des Modells im Hintergrund für den nächsten Lauf in den Cache (Entscheidung 0007). Ohne Modell greift der Template-Text.
- **Austauschbarer LLM-Provider:** `ChatClientFactory` in `Bahamut.Llm` ist der einzige Code, der den Provider kennt (heute Ollama); alles andere sieht nur `IChatClient`. Siehe `docs/decisions/0001-agent-framework-for-rationales.md`.
- **Ein Bus, ein Audit-Trail:** Alles läuft unter `bahamut.>` in den JetStream-Stream `BAHAMUT`.
- **Kill-Switch pro Agent:** `bahamut.control.killswitch.<agent>` mit `{"action":"kill"}` bzw. `"resume"`. Der Agent verstummt, das Envelope lehnt seine Vorschläge ab (E6), und ein abgeschalteter Fleet Dispatch schickt autonome Trucks in die manuelle Disposition (siehe „Steuerung und Resilienz“).

## Projekte

| Projekt | Inhalt |
| --- | --- |
| `Bahamut.Contracts` | Events, Subjects, Minenlayout, Bus-Abstraktion, In-Memory-Bus (keine Pakete) |
| `Bahamut.Scenario` | Szenario-Modell und Compiler: Skript → deterministische Event-Folge; Flotten- und Crew-Simulator, Cloud-Link-Stub (keine Pakete) |
| `Bahamut.Agents.Core` | Agenten-Vertrag, Host-Schleife, Replay, Begründungs-Provider (Cache, Template, Modell im Hintergrund), versionierte Prompt-Templates, Begründungs-Rubrik (keine Pakete) |
| `Bahamut.Llm` | `ChatClientFactory` (Provider aus der Konfiguration), `AgentFrameworkRationaleProvider` (Microsoft Agent Framework, OllamaSharp), `RationaleEvaluation` (Rubrik als lokale Agent-Framework-Evaluation) |
| `Bahamut.Bus.Nats` | NATS-JetStream-Bus (NATS.Net) |
| `Bahamut.Simulator` | Spielt `scenarios/*.yaml` auf den Bus, mit Präsentator-Pausen und Gates für die Schritte von Menschen (`--live-inbox`, `--live-panel`), meldet `sim.status`, betreibt die simulierte Welt live und bleibt im Panel-Modus laufen und nimmt Start, Weiter, Tempo und Reset vom Regie-Panel entgegen (YamlDotNet) |
| `Bahamut.Agents` | Entscheidungslogik und Prompt-Templates der Agenten (keine Pakete): `SafetyRiskAgent` (L2) fusioniert Seismik, Bewetterung, Sprengung, Methan und Crew-Daten → TARP-Stufe + Empfehlung; `FleetDispatchAgent` (L3) plant autonome Trucks innerhalb des Safety Envelope um; `MaintenanceAgent` (L3) schlägt Wartungsfenster für Lüfter vor und zieht sie vor; `ShiftPlanningAgent` (L2) teilt abgezogene Crews neu ein und meldet Verstöße gegen die Ermüdungsregel |
| `Bahamut.Agents.SafetyRisk`, `Bahamut.Agents.FleetDispatch`, `Bahamut.Agents.Maintenance`, `Bahamut.Agents.ShiftPlanning` | Hosts der Agenten: NATS, Konfiguration, LLM-Begründungen (gemeinsames Setup in `Bahamut.Llm.AgentHosting`) |
| `Bahamut.Demo.Kernel` | Deterministischer Kernel: Szenario und alle Komponenten in einem Prozess über eine FIFO-Queue, kein Bus, kein LLM; Prüfung des Begründungs-Caches (keine Pakete) |
| `Bahamut.Safety.ExclusionZone` | Exclusion Zone Controller (Sicherheitsschicht, kein Agent): Sprengung → Zonensperre, Seismik ≥ M1.5 → Halt der Flotte, Methan ≥ 1,0 % → Zonensperre und Halt der Flotte, Halt aufgehoben, sobald seine Ursachen entfallen sind (keine Pakete) |
| `Bahamut.Safety.Envelope` | Safety Envelope (Sicherheitsschicht, kein Agent): prüft vorgeschlagene Fahrbefehle gegen die Regeln E1–E6, genehmigt oder lehnt ab (keine Pakete) |
| `Bahamut.Safety.Host` | Betreibt die Sicherheitsschicht (Exclusion Zone, Envelope) auf NATS |
| `Bahamut.Presentation` | Was die UI und die Kernel-Tabelle zeigen, ohne Blazor: kurze Event-Texte (`EventText`), das Modell des Agenten-Feeds (`Feed`, Filter, Kategorien, Tönungen, Agentenaktivität), Modell und Layout der Minenkarte (`MineMap`, `MapLayout`), die Safety-Officer-Inbox (`Inbox`), das Regie-Panel (`LiveControl`) (keine Pakete) |
| `Bahamut.Web` | Blazor-Server-UI (globales Interactive Server): Live-Agenten-Feed, Minenkarte, Safety-Officer-Inbox und Regie-Panel; veröffentlicht die Events von Inbox und Panel |
| `Bahamut.Tests` | xUnit: Wildcards, Simulationszeit, Compiler, Agentenlogik, Determinismus, Kill-Switch und Rückfall auf manuelle Disposition, Unabhängigkeit vom Cloud-Link, Modell des Agenten-Feeds und Bus-Listener, Modell und Layout der Minenkarte (aus dem Golden Log), Inbox-Modell, Schritt-Akteure, Gates und Kernel-Gleichheit einer Inbox-Entscheidung, Regie-Panel, Lauf-Reset in den Hosts, Methan-TARP, Regel X4 und das Methan-Szenario, Disposition durch Menschen und Aufheben von Halts, simulierte Uhr, Szenario-Regie und ein vollständig live gespielter Lauf gegen das Golden Log, Cache, Begründungsaufrufe im Hintergrund und Cache-Prüfung, Begründungs-Provider mit Fake-`IChatClient`, Prompt-Versionen, Rubrik und Evaluationsset für Begründungen (Live-Lauf optional), Demo-Kernel und Golden Log |

## Loslegen

Für die Bühne startet ein Befehl alles (NATS, Sicherheitsschicht, Agenten, Web-UI, Simulator im Panel-Modus) und prüft den Begründungs-Cache; siehe [Bühnenbetrieb](#bühnenbetrieb):

```bash
scripts/demo.sh start --open   # dann die Show über http://localhost:5080/panel steuern; scripts/demo.sh stop beendet sie
```

Schritt für Schritt, für die Entwicklung:

```bash
dotnet build
dotnet test

# Ganzes Szenario in einem Prozess, ohne NATS, ohne Modell: gibt jedes Event als Tabelle aus
dotnet run --project src/Bahamut.Demo.Kernel                  # oder: -- --jsonl
dotnet run --project src/Bahamut.Demo.Kernel -- methane-section-2   # das Reserve-Szenario
dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache # ist jede Begründung für die Show im Cache?

docker compose up -d          # NATS mit JetStream auf :4222, Monitoring auf :8222
ollama pull gemma4:26b        # optional; ohne Modell: --no-llm

# Terminal 1: deterministische Sicherheitsschicht
dotnet run --project src/Bahamut.Safety.Host

# Terminals 2 und 3: Agenten
dotnet run --project src/Bahamut.Agents.SafetyRisk            # oder: -- --no-llm
dotnet run --project src/Bahamut.Agents.FleetDispatch         # oder: -- --no-llm
dotnet run --project src/Bahamut.Agents.Maintenance           # oder: -- --no-llm
dotnet run --project src/Bahamut.Agents.ShiftPlanning         # oder: -- --no-llm

# Terminal 4: Web-UI, danach http://localhost:5080 (Agenten-Feed), /map (Minenkarte), /inbox (Safety-Officer-Inbox) oder /panel (Regie-Panel) öffnen
dotnet run --project src/Bahamut.Web

# Terminal 5: Szenario (Enter an den Pausen; kein --fast, es überholt die Agenten)
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
# oder der Safety Officer entscheidet in der Inbox (der Simulator wartet bei T+15:00; Enter überspringt):
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --live-inbox
# oder die ganze Show aus dem Browser: Start, Pausen und Akt 5 über http://localhost:5080/panel
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --live-panel --live-inbox
```

Mitlesen auf dem Bus ohne UI (mit der `nats`-CLI): `nats sub "bahamut.>"`. Agenten- und Safety-Hosts beginnen jeden Szenariolauf von vorn (Entscheidung 0009); das Szenario lässt sich also erneut abspielen, ohne sie neu zu starten.

### Demo-Kernel und Golden Log

`Bahamut.Demo.Kernel` spielt ein eingebautes Szenario (`BuiltInScenarios`, per Test identisch zu `scenarios/*.yaml` gehalten) mit allen Komponenten in einem Prozess. Jedes Szenario-Event geht in Registrierungsreihenfolge an jede Komponente (erst die Sicherheitsschicht, ab Inkrement 2, dann die Agenten); ihre Ausgaben kommen in eine FIFO-Queue, die vor dem nächsten Szenario-Event abgearbeitet wird. Agenten laufen über dieselbe `AgentComponent` wie der Live-`AgentHost`, mit Template-Begründungen.

Das vollständige Event-Log jedes eingebauten Szenarios ist in `tests/golden/<szenario>.jsonl` festgeschrieben (JSON Lines, LF): `seismic-after-blast.jsonl` für das Hauptszenario, `methane-section-2.jsonl` für das Reserve-Szenario. Der Golden-Log-Test schlägt bei jeder Änderung an Entscheidungen, Ids, Reihenfolge oder Payloads fehl. Nach einer gewollten Änderung (Gewichte, Schwellwerte, Zeitpunkte, neue Komponenten) neu erzeugen, den Diff prüfen und in der Commit-Nachricht erwähnen:

```bash
BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"
```

### Begründungen vorab erzeugen (für die Bühne)

Agenten warten nie auf das Modell (Entscheidung 0007): Fehlt ein Cache-Eintrag, veröffentlichen sie sofort mit dem Template-Text, und das Modell schreibt seinen Text im Hintergrund nach `rationale-cache/`. Die Show spielt dann die Texte des Modells aus dem Cache, ohne Latenz und byte-gleich. Zum Füllen des Caches startet `scripts/demo.sh prerun` die Hosts mit dem Modell, spielt das Szenario einmal im normalen Tempo, lässt die Agenten ihre Modellaufrufe beenden und führt die Prüfung aus (etwa eine Minute mit gemma4:26b). Von Hand: alle Hosts aus dem Repository-Wurzelverzeichnis ohne `--no-llm` starten, das Szenario einmal im normalen Tempo abspielen (an den Pausen gleich Enter drücken; Warten ist nicht nötig), dann prüfen:

```bash
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache   # Exit-Code 0: vollständig, 2: Einträge fehlen
```

Die Prüfung lässt den Kernel laufen, um jede Begründung zu finden, die das Szenario braucht (sechs für das Hauptszenario: `safety-risk/v2` ×1, `fleet-dispatch/v1` ×2, `maintenance/v1` ×2, `shift-planning/v1` ×1), und listet die fehlenden Cache-Dateien. Sie liest `BAHAMUT_RATIONALE_CACHE` und `Llm__Model` (oder `--cache=verzeichnis`, `--model=tag`; Standard `rationale-cache` und `gemma4:26b`). Fehlen Einträge, die Hosts ihre Arbeit beenden lassen (bei Ctrl+C wartet ein Host auf ausstehende Modellaufrufe, bis zu `Llm__ShutdownTimeoutSeconds`, und protokolliert, was er nicht schreiben konnte) und noch einmal abspielen. Jede Änderung am Szenario oder an einer Prompt-Version macht gecachte Texte ungültig; die Prüfung bemerkt das.

Konfiguration über Umgebungsvariablen: `NATS_URL`, `BAHAMUT_RATIONALE_CACHE`.

Die LLM-Einstellungen stehen im Abschnitt `Llm` von `src/Bahamut.Agents.SafetyRisk/appsettings.json` und lassen sich per Umgebungsvariable überschreiben:

| Einstellung | Umgebungsvariable | Standard |
| --- | --- | --- |
| Provider | `Llm__Provider` | `ollama` (bisher der einzige Provider) |
| Modell (auch das Modell-Tag im Cache) | `Llm__Model` | `gemma4:26b` |
| Endpoint | `Llm__Endpoint` | `http://localhost:11434/` |
| Seed | `Llm__Seed` | `42` |
| Request-Timeout | `Llm__TimeoutSeconds` | `120` |
| Warten auf ausstehende Modellaufrufe beim Beenden | `Llm__ShutdownTimeoutSeconds` | `120` |

Ist das Modell nicht erreichbar, läuft in einen Timeout oder liefert eine leere oder abgeschnittene Antwort, wird nichts gecacht, und der nächste Lauf zeigt wieder den Template-Text.

### Bühnenbetrieb

`scripts/demo.sh` betreibt die Demo auf dem Mac des Präsentators mit einem Befehl (Entscheidung 0010; bash, Docker, .NET SDK):

| Befehl | Was er tut |
| --- | --- |
| `start [--no-build] [--no-llm] [--open] [--scenario=name]` | Startet bei Bedarf NATS (Docker), baut, prüft den Begründungs-Cache (warnt, wenn er unvollständig ist), dann den Safety-Host, die vier Agenten, die Web-UI auf :5080 und den Simulator mit `--live-panel --live-inbox`, jeden erst, wenn der vorige lauscht. Etwa 8 s aus dem Kaltstart. |
| `prerun [--no-build] [--scenario=name]` | Füllt den Begründungs-Cache mit dem Modell (braucht Ollama mit `gemma4:26b`) und prüft ihn danach. |
| `check [--scenario=name]` | Nur die Prüfung des Begründungs-Caches. |
| `status` | Welche Demo-Prozesse laufen und ob NATS, die Web-UI und Ollama antworten. |
| `stop [--nats]` | Beendet die Prozesse, die das Skript gestartet hat (Agenten warten auf ausstehende Modellaufrufe); `--nats` stoppt auch NATS. |

`--scenario=name` spielt `scenarios/<name>.yaml` (Standard `seismic-after-blast`); für das Reserve-Szenario `--scenario=methane-section-2` mit `start` verwenden und seinen Cache einmal mit `prerun --scenario=methane-section-2` füllen (beide Szenarien teilen sich das Cache-Verzeichnis). Das Skript startet nicht, solange andere `Bahamut.*`-Prozesse laufen oder Port 5080 belegt ist (sie würden sich den Bus teilen). Logs und Prozess-Ids liegen in `.demo/` (nicht in git). Die Show läuft offline: Alles spricht nur mit localhost, und mit vollständigem Cache wird das Modell nicht aufgerufen.

`node scripts/stage-run.mjs` spielt die Akte 2–5 in Headless-Chrome so, wie der Präsentator es tut (Start, Weiter nach Akt 3, Freigabe am Inbox-Gate, Trennen und Abschalten an den Gates von Akt 5), und schlägt fehl, wenn nicht jede Begründung in Feed und Inbox der Text des Modells ist. Mit `--scenario=methane-section-2` spielt es stattdessen das Reserve-Szenario (Weiter an den Pausen bei T+06:00 und T+10:00, Freigabe am Gate bei T+08:00); die Demo muss mit demselben `--scenario` gestartet sein, sonst bricht das Skript direkt nach dem Start mit einem Hinweis ab. Mit `--record=datei.mp4` zeichnet es den Lauf als Fallback-Video auf (1920×1080, etwa drei Minuten, ohne Kommentar); `--shots=verzeichnis` speichert Screenshots der Seiten bei den Akten 2, 4 (Inbox), 5 und am Ende. Probenablauf und was zu tun ist, wenn etwas schiefgeht: [docs/rehearsal-checklist.md](docs/rehearsal-checklist.md).

### Begründungs-Prompts und Qualität

- **Versionierte Prompts:** Der Begründungs-Prompt jedes Agenten liegt in einer Template-Datei, z. B. `src/Bahamut.Agents/Prompts/safety-risk.prompt.txt` (in die Assembly eingebettet). Der Kopf enthält `name` und `version`; bei jeder Textänderung die Version erhöhen. Ein Test pinnt den Hash jedes veröffentlichten Prompt-Texts, sodass eine Änderung ohne Versionssprung in der CI fehlschlägt.
- **Cache-Schlüssel:** `rationale-cache/{model}-{promptVersion}-{inputHash}.json`. Eine neue Prompt-Version liefert nie Text, der für einen älteren Prompt geschrieben wurde; nach einem Versionssprung das Szenario einmal abspielen und `--check-cache` ausführen.
- **Rubrik** (`RationaleRubric`, deterministisch): höchstens drei Sätze und 90 Wörter; keine Zahlen, Zeiten oder Bezeichner, die nicht in den Fakten stehen; keine Sicherheitsmaßnahmen über die Empfehlung hinaus; keine Anweisungen („should“, „must“); nennt mindestens zwei Signale und verknüpft sie mit einem Hinweis auf ihr Zusammenwirken.
- **Evaluationsset:** die Empfehlung des Hauptszenarios plus zwei Varianten (starkes seismisches Ereignis ohne Sprengung; alle Signale auf TARP Rot). In der CI laufen aufgezeichnete gemma4:26b-Referenzbegründungen über den `LocalEvaluator` des Agent Framework durch die Rubrik. Gegen das Live-Modell (optional):

```bash
BAHAMUT_LIVE_LLM=1 dotnet test -- --filter-method "*Live_model*" --report-xunit-trx
```

Temperatur 0 und ein fester Seed halten den Wortlaut ähnlich, aber nicht immer byte-gleich zwischen Läufen (beobachtet mit gemma4:26b auf Ollamas MLX-Runner). Erst der Begründungs-Cache macht Bühnenläufe byte-gleich; daher vor einer Vorführung vorab erzeugen.

### Continuous Integration

`.github/workflows/ci.yml` stellt bei jedem Push und Pull Request auf `main` die Pakete wieder her, baut (Release) und führt `dotnet test` auf Microsoft Testing Platform v2 aus, mit dem in `global.json` festgelegten SDK. Der TRX-Report von xUnit wird als Artefakt `test-results` hochgeladen.

Paketversionen stehen nur in `Directory.Packages.props`; `dotnet outdated` sollte nichts zum Aktualisieren melden.

## Agenten-Feed (Web-UI)

`Bahamut.Web` zeigt jedes Bus-Event live unter http://localhost:5080 (Entscheidung 0006). Ein Hintergrunddienst abonniert `bahamut.>`; alle Zuschauer teilen sich einen Feed, jede Seite behält ihre eigenen Filter.

- **Zeilen:** Simulationszeit, Quelle, Subject und ein Kurztext (dieselben Texte wie in der Kernel-Tabelle), das Neueste oben. Farben markieren, was Aufmerksamkeit braucht: Rot für Sperren, Halts, Risiko ab Orange, Empfehlungen, Kill-Switches und einen verlorenen Cloud-Link; Orange für Ablehnungen, markierte Schichtpläne und angehaltene Trucks; Gelb für Entscheidungen von Menschen und gelbes Risiko. Einträge, über die nur ein Mensch entscheiden darf, tragen das Abzeichen „needs a person“.
- **Aufklappen:** Ein Klick auf eine Zeile mit ▸ zeigt die Begründung (mit Modell und Prompt-Version) und die Ids der Belege.
- **Agenten:** ein Chip pro Agent mit Anzahl der Ausgaben und letzter Zeit; der Agent, der zuletzt veröffentlicht hat, ist hervorgehoben, ein abgeschalteter Agent ist markiert.
- **Filter:** „Hide sensor noise“ blendet Sensorwerte und Flottenpositionen aus; ein Quellenfilter zeigt nur eine Komponente.
- **Uhr:** Die Ticks der simulierten Uhr (`sim.tick`, jede simulierte Minute) bewegen die Zeit im Kopf jeder Seite, erscheinen aber nicht als Zeilen.
- **Läufe:** Ein neuer Szenariolauf (sein erstes Event, `sim-0001`) leert den Feed. Der Feed zeigt nur Events, die seit dem Start der UI eingetroffen sind; die UI also vor dem Szenario starten. Die Kopfzeile zeigt, ob der Bus verbunden ist; die UI verbindet sich selbst neu.

### Minenkarte

http://localhost:5080/map (Entscheidung 0006) zeichnet die Mine als schematischen Plan, nicht maßstäblich: den Brecher an der Oberfläche, den Decline, die Sektionen 1–4 auf der Sohle und die Rampe darunter, mit den festen Straßen dazwischen.

- **Zonen** in ihrer TARP-Farbe mit Stufe und seit wann („orange since T+00:12:00“); kein Score, weil Safety Risk nur Stufenwechsel meldet und ein Score veraltet sein könnte (der Feed listet jeden gemeldeten Score mit seiner Zeit); eine gesperrte Zone ist schraffiert und zeigt den Grund der Sperre; „HALT“ markiert eine Zone, in der der Exclusion Zone Controller autonome Fahrzeuge angehalten hat.
- **Trucks** am zuletzt passierten Knoten (◆ autonom, ● bemannt), nie entlang einer Straße animiert: Positionen ändern sich nur, wenn `fleet.state` eintrifft. Ein stehender Truck (angehalten oder wartend auf manuelle Disposition) ist mit „STOP“ markiert. Die Route, die ein Truck fährt, ist gestrichelt; die Seitenleiste nennt sein Ziel und seine Ladezone.
- **Crews** mit ihrer Kopfzahl in der Zone, in der sie sind.
- **Abgelehnte Routen:** Eine Route, die das Envelope abgelehnt hat, wird rot gezeichnet und verblasst innerhalb weniger Sekunden; ist die Simulationszeit weitergelaufen, bleibt sie verblasst, auch wenn die Seite später geöffnet wird; die Seitenleiste listet sie mit den verletzten Regeln und ob eine andere Route genehmigt wurde.
- Ein neuer Szenariolauf leert die Karte, wie den Feed.

### Safety-Officer-Inbox

http://localhost:5080/inbox listet jeden Eintrag, über den nur ein Mensch entscheiden darf (`human-decision`), den ältesten zuerst; die Navigation zeigt, wie viele offen sind (rot und pulsierend, während der Simulator auf einen wartet).

- **Jeder Eintrag** zeigt Art, TARP-Stufe, Agent, Zusammenfassung, markierte Verstöße, die Begründung und ihre Belege (jede Id verlinkt in den Feed). „Ask“ öffnet den Feed beim Eintrag mit hervorgehobener Belegkette; es veröffentlicht nichts und ruft kein Modell auf.
- **Dispatch-truck-Einträge** (Entscheidung 0012): Jeder autonome Truck, der in manueller Disposition wartet (nach dem Kill-Switch oder nach einer Freigabe von „Manual dispatch“), bekommt einen Eintrag mit seinen festen Routen zu den anderen Ladezonen, die kürzeste zuerst. „Dispatch“ veröffentlicht einen Befehl eines Menschen (`fleet.cmd.proposed`, vorgeschlagen von `controller`), mit der Zeit des Simulators; das Safety Envelope bewertet ihn wie jeden Vorschlag. Eine Ablehnung öffnet den Eintrag wieder, mit den verletzten Regeln, sodass eine andere Route gewählt werden kann; erledigt ist der Eintrag, wenn der Truck meldet, dass er den Befehl fährt. Nach Akt 5 wartet hier `truck-a`.
- **Approve / Reject** (mit optionalem Kommentar) veröffentlicht ein `human.decision` (`inbox-<eintrags-id>`, Rolle `safety-officer`) mit der aktuellen Zeit des Simulators; ein zweiter Klick oder ein anderer Browser kann es nicht noch einmal senden. Der Eintrag verlässt die offene Liste, wenn seine Entscheidung vom Bus zurückkommt oder ein neueres Wartungsfenster ihn ersetzt.
- **Was eine Entscheidung bewirkt**, steht auf jedem Eintrag:

| Eintrag | Approve | Reject |
| --- | --- | --- |
| Crew abziehen (`risk.recommendation`) | Die Crews in der Zone werden zur Sammelzone abgezogen | Protokolliert; Safety Risk empfiehlt auf dieser Stufe nicht erneut |
| Manuelle Disposition (`fleet.recommendation`) | Der Truck hält an Ort und Stelle in manueller Disposition und erscheint als Dispatch-truck-Eintrag | Nur protokolliert |
| Wartungsfenster (`maint.window.proposed`) | Nur protokolliert | Nur protokolliert |
| Schichtplan (`shift.roster.proposed`) | Nur protokolliert; markierte Verstöße bleiben dokumentiert | Nur protokolliert |
| Truck disponieren (`fleet.state` in manueller Disposition) | Dispatch: ein Befehl eines Menschen auf der gewählten Route, vom Envelope bewertet, von der Flotte gefahren | – (der Truck wartet) |

- Während der Simulator an einem Gate wartet, nennt ein Banner die Empfehlung und die Zeit, die die Entscheidung tragen wird.

### Regie-Panel

http://localhost:5080/panel steuert die Show, wenn der Simulator mit `--live-panel` gestartet ist (Entscheidung 0009); mit `--live-inbox` dazu entscheidet der Safety Officer in der Inbox.

- **Szenario:** Start spielt einen Lauf (auch, während die Uhr nach einem beendeten Skript noch weiterläuft), Continue setzt an einer Pause fort (an einem Gate überspringt es, ohne etwas zu entscheiden), Reset bricht den Lauf ab; Tempo ×1, ×2 oder ×4. Enter in der Konsole des Simulators wirkt weiterhin als Continue.
- **Waiting for:** An einem Gate nennt das Panel, was das Skript erwartet. Die eigenen Gates des Präsentators sind der Cloud-Link (T+20:00) und der Kill-Switch von Dispatch (T+20:30); der passende Knopf pulsiert. Das Gate des Safety Officers verweist auf die Inbox.
- **Cloud-Link** und **Kill-Switches** für jeden Agenten: dieselben Nachrichten, die das Skript sendet, mit der Zeit des Simulators. Sie wirken jederzeit, nicht nur an einem Gate.
- Agenten- und Safety-Hosts beginnen jeden Lauf von vorn, das Panel kann das Szenario also erneut starten, ohne etwas neu zu starten.

Konfiguration: `NATS_URL`. Mit dem Startprofil wie oben starten (Umgebung Development); mit `--no-launch-profile` zusätzlich `ASPNETCORE_ENVIRONMENT=Development` setzen, sonst werden die Stylesheets nicht ausgeliefert.

## Minenlayout und Flotte

`MineLayout` enthält die Zonen (`section-1` … `section-4`, `section-5-ramp`), ihre Nachbarschaft für die Risikobewertung und einen festen Straßengraphen, der den `decline` (Rampe nach unter Tage) und den `crusher` (Brecher) ergänzt:

```text
crusher ─3000─ decline ─1000─ section-1 ─900─ section-2 ─900─ section-3 ─900─ section-4
                  │                              │                              │
                  └──900── section-5-ramp ──700──┘                              │
                                  └──────────────────600────────────────────────┘
```

Längen in Metern (Demo-Werte). `MineLayout.Routes(from, to)` listet jede Route, die keinen Knoten zweimal besucht, die kürzeste zuerst. Vom Decline nach section-2 ist die Rampe am kürzesten (1.600 m), danach über section-1 (1.900 m); darauf baut Akt 3 auf.

Szenarien deklarieren Trucks unter `trucks:` (`id`, `type`: `autonomous` oder `manned`, Startknoten `start`, Ladezone `loadingPoint`). Jeder startet zu Szenariobeginn auf der kürzesten Route zu seiner Ladezone. Der `FleetSimulator` fährt die Trucks mit 200 m/min, aktualisiert die Positionen bei jedem eintreffenden Event und veröffentlicht `fleet.state` bei jeder Änderung. Er führt nur `fleet.cmd.approved` aus (wenn die Route dort beginnt, wo der Truck steht, den Straßen folgt und der Truck nicht angehalten ist), `fleet.halt` (hält autonome Trucks in der Zone an) und `fleet.halt.lifted` (diese Trucks warten danach im Leerlauf oder wieder in manueller Disposition, wenn sie Menschen gehören). Vorschläge werden nie ausgeführt. Eine genehmigte Route, die in einer Ladezone endet, wird zur neuen `loadingPoint` des Trucks (nach der Umplanung in Akt 3 meldet `truck-a` section-2); Haltebefehle behalten sie.

## Safety Envelope

Agenten schlagen vor, das Envelope entscheidet. Es liest `zone.lock`, `risk.zone` und `fleet.state` und prüft jedes `fleet.cmd.proposed`. E1–E3 gelten für die Knoten, die ein Truck befahren würde (seine Route ohne den Start), sodass ein Truck eine Zone, die um ihn herum gefährlich geworden ist, immer verlassen darf.

| Regel | Prüfung |
| --- | --- |
| E1 | Keine Route durch eine gesperrte Zone (alle Trucks) |
| E2 | Kein autonomer Truck in eine Zone ab Orange |
| E3 | Keine autonome Route durch eine Zone, die an eine Zone ab Orange grenzt (Demo-Regel; trifft `section-5-ramp`) |
| E4 | Fail-safe: ablehnen, wenn der Truck unbekannt ist, die Route nicht beim Truck beginnt, den Straßengraphen verlässt oder noch keine Risikobewertung eingetroffen ist |
| E5 | Das Envelope fährt nie selbst: Es veröffentlicht `envelope.verdict` (mit jeder verletzten Regel) und nur bei Genehmigung den vorgeschlagenen Befehl unverändert auf `fleet.cmd.approved` |
| E6 | Kill-Switch: Jeder Vorschlag eines Agenten mit betätigtem Kill-Switch wird abgelehnt (verwirft auch Vorschläge, die noch unterwegs sind); `resume` hebt das auf |

Zonen, die nie auf `risk.zone` gemeldet wurden, gelten als grün, weil Safety Risk nur bei Stufenwechseln veröffentlicht; E4 stellt sicher, dass dieser Feed begonnen hat. Im Kernel läuft das Envelope nach dem Exclusion Zone Controller. Eine Route aus einem einzigen Knoten ist ein Haltebefehl: Sie befährt keine Zone, daher kann nur E4 sie ablehnen.

## Menschliche Entscheidungen

Empfehlungen, die einen Menschen brauchen, sind `human-decision`-Einträge; die Antwort ist ein `human.decision`-Event (`recommendationId`, `outcome`: `approved` oder `rejected`, `role`, `comment`). In Szenarien vertritt ein `decision:`-Schritt den Safety Officer:

```yaml
  - at: "T+15:00"
    decision: approved
    recommendation: rec-section-4-orange-sim-0007
    role: safety-officer
```

Nur die simulierte Welt handelt danach: `CrewSimulator` zieht jede Crew in der Zone der Empfehlung zur Sammelzone ab (section-1, am Decline), sonst zur nächsten offenen Zone, jeweils nur, wenn sie erreichbar ist, ohne eine gesperrte oder orange Zone zu betreten. Ohne Freigabe bewegt sich nichts. Nach einer Ablehnung empfiehlt Safety Risk für diese Zone auf dieser Stufe nicht erneut, nur bei einer Eskalation (Entscheidung 0004). Live kann der Safety Officer stattdessen in der Inbox entscheiden (Entscheidung 0008): Mit `--live-inbox` veröffentlicht der Simulator geskriptete `decision:`-Schritte nicht, sondern wartet zu ihrer Zeit (ein Gate, gemeldet auf `sim.status`), bis die Inbox entscheidet; Enter überspringt das Gate, dann wird nichts entschieden. Die Inbox versieht ihre Entscheidung mit dieser Zeit, sodass eine Freigabe am Gate genau den Lauf des Kernels ergibt und den Begründungs-Cache trifft. Ohne den Schalter entscheidet das Skript, wie bisher. Die Schritte des Präsentators folgen mit `--live-panel` (Inkrement 13).

## Wartung

`MaintenanceAgent` (L3) nutzt dieselben Signale wie Safety Risk auf andere Weise. Steigende Vibration an einem Lüfter führt zum Vorschlag eines zweistündigen Wartungsfensters zum nächsten Schichtwechsel (Schichten beginnen alle 8 simulierten Stunden ab T+00:00). Ist die Zone des Lüfters auf Orange oder höher und niemand darin, steht die Produktion dort ohnehin still, also wird das Fenster auf jetzt vorgezogen, einmal pro Lüfter; der neue Vorschlag nennt den, den er ersetzt (`supersedes`). Der Agent prüft bei jedem Vibrations-, `risk.zone`- und `crew.position`-Event neu. Fenster sind `human-decision`-Vorschläge auf `maint.window.proposed` (Wartung in einer orangen Zone braucht eine Freigabe zum Wiederbetreten), mit einer Begründung aus `Prompts/maintenance.prompt.txt`.

## Schichtplanung

`ShiftPlanningAgent` (L2) reagiert, wenn eine Crew eine Zone ab Orange verlässt (ein Abzug). Er schlägt vor, wo die Crew bis zum nächsten Schichtwechsel arbeitet (`ShiftCalendar`: 8-Stunden-Schichten ab T+00:00): die nächste offene Abbausektion, nicht gesperrt, unter Orange, ohne autonomen Truck darin oder auf dem Weg dorthin. Für jede Person rechnet er die bis dahin geleisteten Stunden hoch (Stunden zu Szenariobeginn aus der `members:`-Liste des Szenarios plus die Zeit, seit die Crew zum ersten Mal gesehen wurde) und markiert alle über 10 Stunden. Ausgabe: `shift.roster.proposed` (`ShiftRosterProposal`, `human-decision`) mit einer Begründung aus `Prompts/shift-planning.prompt.txt`.

## Fleet Dispatch

`FleetDispatchAgent` (L3) reagiert auf `risk.zone` ab Orange und auf `zone.lock`. Jeder autonome Truck, dessen restliche Route eine geschlossene Zone befährt (gesperrt oder ab Orange), wird umgeplant:

1. **Ziel:** bleibt, wenn es noch offen ist; sonst die nächste Ladezone (section-1 … section-4), die nicht gesperrt, unter Orange und frei von Crews ist. Autonome Trucks laden nicht dort, wo Menschen arbeiten.
2. **Routen:** die festen Routen dorthin, die kürzeste zuerst. Dispatch bewertet Routen nicht; das macht das Envelope. Bei einer Ablehnung wird die nächste Route vorgeschlagen.
3. **Aufgeben:** nach drei Ablehnungen (oder ohne Route oder Ziel) schlägt Dispatch einen Halt am aktuellen Ort vor und veröffentlicht `fleet.recommendation` „Manual dispatch“ als `human-decision`.

Jeder Vorschlag und jede Empfehlung enthält Belege (Auslöser und Ablehnungen) und eine Begründung aus `Prompts/fleet-dispatch.prompt.txt` (im Kernel Template-Text).

## Steuerung und Resilienz

Akt 5: Ausfälle ändern nichts an der Sicherheit (Entscheidung 0005).

- **Cloud-Link:** `cloud.disconnect` und `cloud.reconnect` (auf `bahamut.control`) schalten den Stub `cloud-link`, der `cloud.status` bei Änderungen meldet. Kein Agent, keine Sicherheitsregel und kein Simulator liest ihn; ein Test zeigt, dass der Lauf mit und ohne Cloud-Ausfall ansonsten identisch ist.
- **Kill-Switch:** Ein Skriptschritt `action: kill` (oder `resume`) mit `target: <agent>` veröffentlicht auf dem Kill-Switch-Subject dieses Agenten, dieselbe Nachricht, die das Regie-Panel sendet. Solange der Agent abgeschaltet ist, veröffentlicht er nichts. Das Envelope lehnt jeden Vorschlag eines abgeschalteten Agenten ab (E6), sodass ein noch unterwegs befindlicher Vorschlag verworfen wird.
- **Rückfall auf manuelle Disposition:** Wird `fleet-dispatch` abgeschaltet, hält die simulierte Flotte jeden autonomen Truck, der wartet oder fährt, an Ort und Stelle an, mit Status `manual-dispatch`. Angehaltene Trucks bleiben angehalten, bemannte Trucks fahren weiter. Ein Truck in manueller Disposition gehört Menschen: Er ignoriert Befehle von Dispatch für den Rest des Laufs, auch nach `resume` und nachdem ein Mensch ihn disponiert hat. Ein Mensch disponiert ihn aus der Inbox (Entscheidung 0012); die Freigabe einer „Manual dispatch“-Empfehlung übergibt einen Truck auf dieselbe Weise.
- Exclusion Zone Controller und Envelope arbeiten unverändert: Ein Kernel-Test mit Sprengung und seismischem Ereignis nach dem Kill-Switch ergibt dieselben Sperren und Halts wie ohne ihn.

## Erwarteter Ablauf im Hauptszenario

| Simulationszeit | Ereignis | Exclusion Zone Controller | Safety Risk für `section-4` |
| --- | --- | --- | --- |
| T−05:00 | crew-a (6 Personen) in section-4 | – | Score 0,20 · grün |
| T+00:00 | Sprengung in section-3 (Nachbarzone) | **section-3 gesperrt** (Wiederbetreten nach Sprengung) bis T+00:30 | Score 0,35 · **gelb** |
| T+11:30 | Vibration an fan-4b steigt | – | Score 0,55 · gelb |
| T+12:00 | Seismisches Ereignis M1.8 nahe section-4 | **Halt autonomer Fahrzeuge in section-4** (≥ M1.5) | Score 0,90 · **orange** → Empfehlung: Crew abziehen (Entscheidung beim Menschen) |
| T+12:00 | Akt 3: Fleet Dispatch plant `truck-a` nach section-2 um | Envelope **lehnt** decline → Rampe → section-2 **ab** (**E3**), **genehmigt** decline → section-1 → section-2 | – |
| T+15:00 | Akt 4: Der Safety Officer **gibt** den Abzug **frei** | – | crew-a wechselt nach section-1 (durch `crew-sim`); section-4 bleibt orange (0,70) |
| T+15:00 | Schichtplanung teilt crew-a neu ein | – | crew-a arbeitet bis T+08:00 in section-1 (nach section-2 kommt `truck-a`); **markiert:** der Schlosser käme auf 10,6 h (> 10 h) |
| T+11:30 / T+15:00 | Wartung an fan-4b | – | Fenster zum nächsten Schichtwechsel (T+08:00) vorgeschlagen; nach dem Abzug von crew-a ist section-4 orange und leer, das Fenster wird auf T+15:00 **vorgezogen** |
| T+20:00 | Akt 5: Cloud-Link fällt aus | – | Nur `cloud.status` ändert sich; sonst reagiert nichts |
| T+20:30 | Akt 5: Präsentator schaltet `fleet-dispatch` ab | Envelope würde jeden weiteren Dispatch-Vorschlag ablehnen (**E6**) | `truck-a` hält für die **manuelle Disposition** an (gemeldet bei section-1, auf dem Weg nach section-2) |

Trucks: `truck-a` (autonom) fährt crusher → decline → Rampe → section-4 und passiert den Decline bei T+10:00; `truck-b` (bemannt) fährt nach section-1 und kommt bei T+15:00 an. Bei T+12:00 steht `truck-a` am Decline, außerhalb von section-4, also findet der Halt dort keinen Truck; Fleet Dispatch schickt ihn dann nach section-2 (in section-1 arbeitet crew-b, section-3 ist gesperrt, section-4 ist orange). Er fährt nie in section-4.

Im Kernel kommt zuerst die simulierte Welt (Flotte), dann die Sicherheitsschicht, dann die Agenten; zur selben Simulationszeit handelt die Sicherheitsschicht vor jedem Agenten. Die Uhr läuft nach dem Skript eine Stunde weiter (Entscheidung 0013): Die Sperre von section-3 wird bei T+30:00 aufgehoben und der Halt in section-4 bei T+42:00, beides nach dem letzten geskripteten Schritt bei T+20:30. Durch die Ticks melden Trucks ihre Ankunft, wenn sie ankommen: beide Trucks am Decline bei T+10:00, `truck-a` in section-1 bei T+17:00.

Gewichte und Schwellwerte sind Demo-Werte (`SafetyRiskAgent.Assess`, `ExclusionZoneRules`), keine echten TARP- oder Minenstandard-Werte.

## Methan-Szenario

`scenarios/methane-section-2.yaml` ist das Reserve-Skript für Rückfragen zu Gas (Entscheidung 0011). Ein Gasmelder meldet `sensor.gas` (`GasReading`: Sensor, Zone, Gas, Volumenprozent); ausgewertet wird nur Methan. Szenarioschritt:

```yaml
  - at: "T+10:00"
    event: sensor.gas
    sensor: gas-2
    zone: section-2
    gas: methane      # der Standard
    percent: 1.3
```

**Methan-TARP** (`MethaneTarp`, `TARP-GAS-001`, Demo-Werte), von Safety Risk und dem Exclusion Zone Controller gleichermaßen genutzt:

| Methan | Stufe | Score bei Safety Risk | Exclusion Zone Controller (X4) |
| --- | --- | --- | --- |
| unter 0,5 % | grün | – | hebt eine Gas-Sperre auf |
| ab 0,5 % | gelb | +0,30 | – (hält eine bestehende Gas-Sperre) |
| ab 1,0 % | orange | +0,60 | **sperrt die Zone** („flammable gas“) und **hält autonome Fahrzeuge** dort an |
| ab 2,0 % | rot | +0,95 | wie Orange |

Der letzte Messwert einer Zone gilt bis zum nächsten. Sein Score entspricht der Schwelle seiner Stufe, sodass Methan allein mindestens seine eigene Stufe erreicht und die anderen Signale hinzukommen. Eine Zone, die durch eine Sprengung und durch Gas gesperrt ist, wird erst freigegeben, wenn beides vorbei ist.

Erwarteter Ablauf (`dotnet run --project src/Bahamut.Demo.Kernel -- methane-section-2`):

| Simulationszeit | Ereignis | Exclusion Zone Controller | Safety Risk für `section-2` und die anderen Agenten |
| --- | --- | --- | --- |
| T−05:00 | crew-c (3 Personen) in section-2; `truck-a` (autonom) fährt über die Rampe nach section-2 | – | Score 0,20 · grün |
| T+04:00 | Vibration an fan-2a steigt | – | Score 0,40 · **gelb**; Wartung schlägt ein Fenster zum Schichtwechsel vor (T+08:00) |
| T+05:00 | Methan 0,3 % | – | (unter dem TARP) |
| T+06:00 | Methan 0,6 % (für sich gelb) | – | Score 0,70 · **orange** → Empfehlung `TARP-GAS-001`: crew-c abziehen; Fleet Dispatch plant `truck-a` nach section-4 um (Envelope genehmigt) |
| T+06:00 | Präsentator-Pause | | |
| T+08:00 | Der Safety Officer **gibt frei** (live das Inbox-Gate) | – | crew-c wechselt nach section-1; Score 0,50 · gelb; Wartung zieht das Fenster vor; Schichtplanung teilt crew-c section-1 zu |
| T+10:00 | Methan 1,3 % | **section-2 gesperrt** (flammable gas), **Halt autonomer Fahrzeuge in section-2** | Score 0,80 · orange; keine Empfehlung, niemand ist mehr dort |
| T+10:00 | Präsentator-Pause | | |
| T+14:00 | Methan 0,4 % | **section-2 freigegeben** (unter 0,5 %) und ihr **Halt aufgehoben** (X5) | Score 0,20 · grün |

Für die Bühne: einmal `scripts/demo.sh prerun --scenario=methane-section-2` (fünf Begründungen), dann `scripts/demo.sh start --scenario=methane-section-2`. Panel und Inbox funktionieren wie im Hauptszenario. Probe und Fallback-Video: `node scripts/stage-run.mjs --scenario=methane-section-2 [--record=datei.mp4]` (mit den Standard-Haltezeiten etwa dreieinhalb Minuten).

## Bekannte Einschränkungen

- **Auflösung von einer Minute:** Die Uhr tickt jede simulierte Minute, eine Ankunft oder Freigabe wird also zur nächsten vollen Minute (oder zum nächsten geskripteten Schritt) gemeldet, höchstens eine Minute zu spät. Sie steht an Pausen und Gates still und eine Stunde nach dem Skript (Entscheidung 0013).
- **Reihenfolge live:** Nur der Kernel garantiert die Reihenfolge Welt → Sicherheitsschicht → Agenten; getrennte Prozesse auf NATS tun das nicht.
- **Halts und Trucks von Menschen:** Ein seismischer Halt wird 30 simulierte Minuten nach dem letzten starken Ereignis aufgehoben (Regel X5); im Hauptszenario geschieht das bei T+42:00, während die Uhr nach dem Skript weiterläuft. Ein Truck, der an Menschen übergeben wurde, bleibt für den Rest des Laufs manuell. Eine abgelehnte Empfehlung unterdrückt ihre Zone auf dieser Stufe für den Rest des Laufs.
- **Kein Replay in der UI:** Feed und Karte starten leer und zeigen nur Events, die eintreffen, während sie laufen.
- **Die Karte zeigt die letzte Meldung:** Trucks stehen am zuletzt passierten Knoten (am Ende ist `truck-a` in section-1 gezeichnet, obwohl er auf dem Weg nach section-2 angehalten hat).
- **Reset bricht nur den Simulator ab:** Ausgaben, an denen ein Agent für den abgebrochenen Lauf noch arbeitete, können nach dem Reset erscheinen; der nächste Start beginnt überall einen frischen Lauf (Entscheidung 0009).
- **Resume mit veraltetem Zustand:** Ein abgeschalteter Agent überspringt alle Events und arbeitet nach `resume` mit dem Wissensstand von vor dem Abschalten.
- **Crews wechseln sofort:** Ein Abzug hat keine Wegzeit. Die Freigabe eines Wartungsfensters oder eines Schichtplans wird nur protokolliert (Entscheidungen 0004, 0008).
- **Entscheidungen vor dem Gate:** Eine Inbox-Entscheidung, die fällt, bevor der Simulator die geskriptete Zeit erreicht, trägt die frühere Zeit; dieser Lauf weicht dann vom Kernel ab (und verfehlt womöglich den Begründungs-Cache).
- **LLM-Text ist nicht byte-reproduzierbar** zwischen Läufen (gemma4:26b auf Ollamas MLX-Runner); der Begründungs-Cache macht Bühnenläufe identisch.
- **Der erste Lauf zeigt Template-Text:** Mit leerem Cache ist jede Begründung der Template-Text; der Text des Modells erscheint ab dem nächsten Lauf (Entscheidung 0007).

## Nächste Schritte

Alle geplanten Inkremente sind erledigt. Offene Ideen: Befehle von Menschen für Wartungsfenster und Schichtpläne (bisher nur protokolliert), entlang der Straßen animierte Trucks.
