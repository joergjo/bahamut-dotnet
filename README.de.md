# Bahamut – Agentic Mine Safety Demo

[![CI](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml)

Grundgerüst für die Demo „Agentische KI in der Platinmine“ (Management-Fassung, Akte 2–5).
.NET 10, NATS JetStream als Bus, lokales LLM (gemma4:26b über Ollama) nur für Begründungstexte.

## Leitprinzipien im Code

- **Agenten sind reine Funktionen:** `IAgent<TState>.Decide(state, event) → (state, outputs)`. Keine Systemzeit, kein Zufall, kein I/O.
- **Simulierte Uhr:** Alle Zeiten sind `SimTimeMs` relativ zu T+0. Echte Zeit bestimmt nur das Tempo des Simulators. Ein Tick pro simulierter Minute (`bahamut.sim.tick`, ins Szenario kompiliert) lässt Trucks pünktlich ankommen und Sperren pünktlich aufheben; der Kernel spielt dieselben Ticks (Entscheidung 0013).
- **LLM erklärt, entscheidet nie:** Nach der Entscheidung holt der Host die Begründung aus einem Cache, geschlüsselt nach Modell, Prompt-Version und `InputHash`. Fehlt der Eintrag, veröffentlicht der Agent sofort mit einem deterministischen Template-Text, und ein Microsoft-Agent-Framework-Agent (zustandslos, keine Tools, Temperatur 0, fester Seed, Reasoning aus) schreibt den Text des Modells im Hintergrund für den nächsten Lauf in den Cache (Entscheidung 0007). Ohne Modell greift der Template-Text.
- **Agenten handeln innerhalb von Leitplanken:** Ein Agent darf nur dort selbst handeln, wo das Safety Envelope ihn vorher prüft: bei den Routen von Fleet Dispatch und seit Inkrement 23 bei den Routine-Buchungen von Maintenance. Alles, was Menschen betrifft, und das Wiederbetreten einer orangen Zone bleibt die Entscheidung eines Menschen.
- **Das Modell fragen, nur lesend:** Im Q&A-Modus kann ein Mensch zu einer ausgewählten Ausgabe fragen; das lokale Modell antwortet nur aus der Belegkette dieser Ausgabe, hinter demselben Cache und Rückfall, vor der Anzeige gegen die Belege geprüft, als Modelltext gekennzeichnet, und nichts, was es schreibt, ändert eine Entscheidung oder geht auf den Bus (Inkrement 27).
- **Austauschbarer LLM-Provider:** `ChatClientFactory` in `Bahamut.Llm` ist der einzige Code, der den Provider kennt (heute Ollama); alles andere sieht nur `IChatClient`. Siehe `docs/decisions/0001-agent-framework-for-rationales.md`.
- **Ein Bus, ein Audit-Trail:** Alles läuft unter `bahamut.>` in den JetStream-Stream `BAHAMUT`.
- **Kill-Switch pro Agent:** `bahamut.control.killswitch.<agent>` mit `{"action":"kill"}` bzw. `"resume"`. Der Agent verstummt, das Envelope lehnt seine Vorschläge ab (E6), und ein abgeschalteter Fleet Dispatch schickt autonome Trucks in die manuelle Disposition (siehe „Steuerung und Resilienz“).
- **Kill-Switches auf jeder Ebene, ausgelöst von Menschen:** Neben dem Schalter jedes Agenten kann ein Mensch die Autonomie abschalten (jeder autonome Truck wartet auf einen Menschen) oder alle Agenten (ein standortweiter Kill-Switch), die Arbeit in einer Zone stoppen (nur ein Mensch nimmt sie wieder auf) oder sie evakuieren: `bahamut.human.command`, ausgeführt von der Sicherheitsschicht und der simulierten Welt (Entscheidung 0015).
- **Erfolgskennzahlen, als Demo-Werte:** Tonnen pro Truck-Stunde, autonome Auslastung, Stillstandsminuten, die Exposition von Menschen und die Ausfallzeit der Lüfter ergeben sich aus dem Event-Strom, live im Leitstand und im Kernel, neben einer Funk-Baseline ohne Agenten (Entscheidung 0016).
- **Stille führt in den sicheren Zustand:** Der Safety-Host und jeder eingeschaltete Agent veröffentlichen bei jedem Uhr-Tick einen Heartbeat (`bahamut.heartbeat.<component>`). Fehlt der von Safety Risk, traut das Envelope seinen Risikostufen nicht mehr (E4); fehlt der des Safety-Hosts, hält die simulierte Flotte ihre autonomen Trucks an (Entscheidung 0014).

## Projekte

| Projekt | Inhalt |
| --- | --- |
| `Bahamut.Contracts` | Events, Subjects, Minenlayout, Bus-Abstraktion, In-Memory-Bus (keine Pakete) |
| `Bahamut.Scenario` | Szenario-Modell und Compiler: Skript → deterministische Event-Folge; Flotten- und Crew-Simulator; die Menschen der Funk-Baseline (`RadioPeople`) (keine Pakete) |
| `Bahamut.Agents.Core` | Agenten-Vertrag, Host-Schleife, Replay, Begründungs-Provider (Cache, Template, Modell im Hintergrund), versionierte Prompt-Templates, Begründungs-Rubrik, die Belegprüfung für Antworten (`AnswerGrounding`) (keine Pakete) |
| `Bahamut.Llm` | `ChatClientFactory` (Provider aus der Konfiguration), `AgentFrameworkRationaleProvider` (Microsoft Agent Framework, OllamaSharp), `RationaleEvaluation` (Rubrik als lokale Agent-Framework-Evaluation), `GroundedAnswerProvider` und `AnswerEvaluation` (der Modellaufruf von Ask mit Timeout und seine Belegprüfung, Inkrement 27) |
| `Bahamut.Bus.Nats` | NATS-JetStream-Bus (NATS.Net) |
| `Bahamut.Simulator` | Spielt `scenarios/*.yaml` auf den Bus, mit Präsentator-Pausen und Gates für die Schritte von Menschen (`--live-inbox`, `--live-panel`), meldet `sim.status`, betreibt die simulierte Welt live und bleibt im Panel-Modus laufen und nimmt Start, Weiter, Tempo und Reset vom Panel entgegen (YamlDotNet) |
| `Bahamut.Agents` | Entscheidungslogik und Prompt-Templates der Agenten (keine Pakete): `SafetyRiskAgent` (L2) fusioniert Seismik, Bewetterung, Sprengung, Methan und Crew-Daten → TARP-Stufe + Empfehlung; `FleetDispatchAgent` (L3) plant autonome Trucks innerhalb des Safety Envelope um; `MaintenanceAgent` (L3) schlägt Wartungsfenster für Lüfter vor und zieht sie vor; `ShiftPlanningAgent` (L2) teilt abgezogene Crews neu ein und meldet Verstöße gegen die Ermüdungsregel |
| `Bahamut.Agents.SafetyRisk`, `Bahamut.Agents.FleetDispatch`, `Bahamut.Agents.Maintenance`, `Bahamut.Agents.ShiftPlanning` | Hosts der Agenten: NATS, Konfiguration, LLM-Begründungen (gemeinsames Setup in `Bahamut.Llm.AgentHosting`) |
| `Bahamut.Demo.Kernel` | Deterministischer Kernel: Szenario und alle Komponenten in einem Prozess über eine FIFO-Queue, kein Bus, kein LLM; Erfolgskennzahlen mit Agenten und in der Funk-Baseline (`--baseline`); Prüfung des Caches für Begründungen und vorgegebene Antworten (keine Pakete) |
| `Bahamut.Safety.ExclusionZone` | Exclusion Zone Controller (Sicherheitsschicht, kein Agent): Sprengung → Zonensperre, Seismik ≥ M1.5 → Halt der Flotte, Methan ≥ 1,0 % → Zonensperre und Halt der Flotte, Menschen und ein autonomer Truck in einer Zone → Halt der Flotte, Halt aufgehoben, sobald seine Ursachen entfallen sind (keine Pakete) |
| `Bahamut.Safety.Envelope` | Safety Envelope (Sicherheitsschicht, kein Agent): prüft vorgeschlagene Fahrbefehle gegen die Regeln E1–E7 und die Wartungsbuchungen eines Agenten gegen E8–E10, genehmigt oder lehnt ab (keine Pakete) |
| `Bahamut.Safety.Host` | Betreibt die Sicherheitsschicht (Exclusion Zone, Envelope) auf NATS |
| `Bahamut.Presentation` | Was die UI und die Kernel-Tabelle zeigen, ohne Blazor: kurze Event-Texte (`EventText`), das Modell des Agenten-Feeds (`Feed`, Filter, Kategorien, Tönungen, Agentenaktivität), Modell und Layout der Minenkarte (`MineMap`, `MapLayout`, Trucks zwischen Knoten in `TruckMotion`), die Safety-Officer-Inbox (`Inbox`), das Präsentator-Panel (`LiveControl`), die Aktivitätsspalte des Leitstands und die Reihenfolge unter „Needs a person“ (`ActivityStream`, `NeedsAPerson`), die Erfolgskennzahlen und die Funk-Baseline (`KpiMeter`, `RadioBaseline`, `KpiStrip`, `KpiTiles`), die vorgegebenen Fragen von Ask, der Prompt über eine Belegkette und die Template-Antwort (`Ask`, `Prompts/ask.prompt.txt`) (keine Pakete) |
| `Bahamut.Web` | Blazor-Server-UI (globales Interactive Server): der Leitstand (Karte, „Needs a person“, Agentenaktivität, Präsentator-Steuerung und Kill-Switches auf einer Seite), das vollständige Log sowie die älteren Seiten für Karte, Inbox und Panel als Rückfall; veröffentlicht die Entscheidungen und Befehle von Menschen und die Befehle des Präsentators; beantwortet Ask im eigenen Prozess (`AskService`, nichts auf dem Bus) und füllt die vorgegebenen Antworten (`--fill-answers`) |
| `Bahamut.Tests` | xUnit: Wildcards, Simulationszeit, Compiler, Agentenlogik, Determinismus, Kill-Switch und Rückfall auf manuelle Disposition, Modell des Agenten-Feeds und Bus-Listener, Modell und Layout der Minenkarte (aus dem Golden Log), Herkunft, Kennzeichnung von Modelltext, Karten-Callouts und Urteile, Trucks zwischen Knoten, einmalige Effekte und Akt-Untertitel (gegen beide Golden Logs festgeschrieben), der Handlungsbogen (schrittweises Aufdecken, stilles Wartungsfenster, Wartung und Ermüdung in der Inbox, Abschlusskarte), einfache Sprache (Regelkatalog, Texte ohne Codes, Vorschlag und Urteil als eine Zeile, kurze Karten, Abschlusskarte auf Bestätigung), Inbox-Modell, Aktivitätsspalte des Leitstands und Reihenfolge unter „Needs a person“, Schritt-Akteure, Gates und Kernel-Gleichheit einer Inbox-Entscheidung, Präsentator-Panel, Lauf-Reset in den Hosts, Methan-TARP, Regel X4 und das Methan-Szenario, Befehle von Menschen (Arbeitsstopp und Regel X7, Evakuieren, Autonomie und alle Agenten aus/an, jeweils an einem Gate mit festgeschriebenem Log; nichts, was ein Agent veröffentlicht, hebt die Sperre eines Menschen auf), Erfolgskennzahlen (gegen beide Golden Logs festgeschrieben) und die Funk-Baseline (festgeschriebene Logs und Werte, die Regeln des Kernels, Szenario-Erkennung, die Live-Leiste), Szenario-Regie und ein vollständig live gespielter Lauf gegen das Golden Log, Cache, Begründungsaufrufe im Hintergrund und Cache-Prüfung, Qualifikationsregeln in der Schichtplanung (ein ausfallender Lüfter braucht einen Schlosser in der Schicht, eine Sektion braucht einen Steiger), Wartungsbuchungen (Envelope-Regeln E8–E10, eine abgelehnte Buchung geht an einen Menschen, Stornieren nur durch einen Menschen, Callouts für Buchung und Storno, geplante gegen ungeplante Ausfallzeit der Lüfter), Ask (Vorgaben, der Prompt enthält nur die Kette, stabile Schlüssel der Vorgaben, Belegprüfung, Template-Antwort bei Fehler oder Timeout, nichts wird veröffentlicht), Begründungs-Provider mit Fake-`IChatClient`, Prompt-Versionen, Rubrik und Evaluationsset für Begründungen (Live-Lauf optional), Demo-Kernel und Golden Log |

## Loslegen

Für die Bühne startet ein Befehl alles (NATS, Sicherheitsschicht, Agenten, Web-UI, Simulator im Panel-Modus) und prüft den Begründungs-Cache; siehe [Bühnenbetrieb](#bühnenbetrieb):

```bash
scripts/demo.sh start --open   # dann die Show im Leitstand steuern, http://localhost:5080; scripts/demo.sh stop beendet sie
```

Schritt für Schritt, für die Entwicklung:

```bash
dotnet build
dotnet test

# Ganzes Szenario in einem Prozess, ohne NATS, ohne Modell: gibt jedes Event als Tabelle aus
dotnet run --project src/Bahamut.Demo.Kernel                  # oder: -- --jsonl
dotnet run --project src/Bahamut.Demo.Kernel -- methane-section-2   # das Reserve-Szenario
dotnet run --project src/Bahamut.Demo.Kernel -- --baseline    # die Funk-Baseline: keine Agenten, Menschen am Funk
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

# Terminal 4: Web-UI, danach http://localhost:5080 (Leitstand) oder /log (vollständiges Event-Log) öffnen
dotnet run --project src/Bahamut.Web

# Terminal 5: Szenario (Enter an den Pausen; kein --fast, es überholt die Agenten und schaltet den Heartbeat-Fail-safe ab)
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
# oder der Safety Officer entscheidet in der Inbox (der Simulator wartet bei T+15:00 und T+16:00; Enter überspringt):
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --live-inbox
# oder die ganze Show aus dem Browser: Start, Pausen, Entscheidungen und Akt 5 im Leitstand, http://localhost:5080
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --live-panel --live-inbox
```

Mitlesen auf dem Bus ohne UI (mit der `nats`-CLI): `nats sub "bahamut.>"`. Agenten- und Safety-Hosts beginnen jeden Szenariolauf von vorn (Entscheidung 0009); das Szenario lässt sich also erneut abspielen, ohne sie neu zu starten.

### Demo-Kernel und Golden Log

`Bahamut.Demo.Kernel` spielt ein eingebautes Szenario (`BuiltInScenarios`, per Test identisch zu `scenarios/*.yaml` gehalten) mit allen Komponenten in einem Prozess. Jedes Szenario-Event geht in Registrierungsreihenfolge an jede Komponente (erst die Sicherheitsschicht, ab Inkrement 2, dann die Agenten); ihre Ausgaben kommen in eine FIFO-Queue, die vor dem nächsten Szenario-Event abgearbeitet wird. Agenten laufen über dieselbe `AgentComponent` wie der Live-`AgentHost`, mit Template-Begründungen.

Das vollständige Event-Log jedes eingebauten Szenarios ist in `tests/golden/<szenario>.jsonl` festgeschrieben (JSON Lines, LF): `seismic-after-blast.jsonl` für das Hauptszenario, `methane-section-2.jsonl` für das Reserve-Szenario. Der Golden-Log-Test schlägt bei jeder Änderung an Entscheidungen, Ids, Reihenfolge oder Payloads fehl. Nach einer gewollten Änderung (Gewichte, Schwellwerte, Zeitpunkte, neue Komponenten) neu erzeugen, den Diff prüfen und in der Commit-Nachricht erwähnen:

```bash
BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"
```

### Erfolgskennzahlen und die Funk-Baseline

Nach der Tabelle gibt der Kernel die Erfolgskennzahlen des Capstones für den Lauf mit Agenten und für die **Funk-Baseline** aus, über dieselbe Zeit (den ganzen Lauf, das Skript plus eine Stunde; Entscheidung 0016). Alle sind Demo-Werte aus einer simulierten Mine:

| Kennzahl | Wie sie gezählt wird |
| --- | --- |
| Tonnen pro Truck-Stunde | 60 t pro Ladung (ein Truck erreicht seine Ladezone) über die Stunden, die jeder Truck im Einsatz war |
| Autonomie | Anteil der Zeit der autonomen Trucks, in der sie nicht angehalten waren, nicht auf einen Menschen warteten und nicht im sicheren Zustand standen |
| Stillstand | Minuten autonomer Trucks, die angehalten waren, auf einen Menschen warteten oder im sicheren Zustand standen |
| Exposition | Personenminuten in einer Zone, die die Sicherheitsschicht geschlossen hat (gesperrt oder angehalten); sie steht für Arbeitsunfälle mit Ausfallzeit |
| Ausfallzeit der Lüfter | Minuten, die ein ausfallender Lüfter außer Betrieb ist, gebucht oder erwartet (Inkrement 23): Ein Fenster, das vor dem Ausfall geplant wurde (von Maintenance gebucht oder von einem Menschen genehmigt), zählt seine zwei Stunden; ein Lüfter, für den niemand geplant hat, fällt 10 h nach seinem ersten steigenden Messwert aus und ist 4 h außer Betrieb. Gezählt über den eigenen Horizont des Lüfters, auch Stunden nach dem Lauf |

Die Funk-Baseline spielt dasselbe Szenario ohne Agenten: Die Welt und der Exclusion Zone Controller laufen, es gibt kein Envelope, und vom Skript bleiben nur die Schritte der Welt. Menschen handeln über Funk nach festen Verzögerungen, jeweils nur, solange die Zone noch geschlossen ist. Der Disponent hält Trucks, die in eine geschlossene Zone fahren, nach 5 Minuten an, und der Schichtleiter ruft die Crews nach 10 Minuten heraus (`RadioPeople`). `--baseline` gibt die Event-Tabelle der Baseline aus.

| Szenario | Mit Agenten / Funk-Baseline |
| --- | --- |
| `seismic-after-blast` | 14,1 / 14,1 t pro Truck-Stunde, Autonomie 30 % / 100 %, Stillstand 119 / 0 Truck-Minuten, Exposition 18 / 60 Personenminuten, Ausfallzeit der Lüfter 120 / 240 min |
| `methane-section-2` | 45,6 / 45,6 t pro Truck-Stunde, Autonomie 100 % / 97 %, Stillstand 0 / 2 Truck-Minuten, Exposition 0 / 18 Personenminuten, Ausfallzeit der Lüfter 120 / 240 min |

Mit Agenten verlassen Menschen die geschlossene Zone früher (der genehmigte Abzug); ohne sie behalten Trucks ihre Autonomie, weil niemand einen Agenten abschaltet, wie es Akt 5 tut. Die Zahlen sind gegen beide Golden Logs festgeschrieben.

### Begründungen vorab erzeugen (für die Bühne)

Agenten warten nie auf das Modell (Entscheidung 0007): Fehlt ein Cache-Eintrag, veröffentlichen sie sofort mit dem Template-Text, und das Modell schreibt seinen Text im Hintergrund nach `rationale-cache/`. Die Show spielt dann die Texte des Modells aus dem Cache, ohne Latenz und byte-gleich. Zum Füllen des Caches startet `scripts/demo.sh prerun` die Hosts mit dem Modell, spielt das Szenario einmal im normalen Tempo, lässt die Agenten ihre Modellaufrufe beenden, schreibt die vorgegebenen Antworten von Ask (siehe unten) und führt die Prüfung aus (etwa eine Minute mit gemma4:26b). Von Hand: alle Hosts aus dem Repository-Wurzelverzeichnis ohne `--no-llm` starten, das Szenario einmal im normalen Tempo abspielen (an den Pausen gleich Enter drücken; Warten ist nicht nötig), dann prüfen:

```bash
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache   # Exit-Code 0: vollständig, 2: Einträge fehlen
```

Die Prüfung lässt den Kernel laufen, um jede Begründung zu finden, die das Szenario braucht (vierzehn für das Hauptszenario: `safety-risk/v2` ×1, `fleet-dispatch/v1` ×10, `maintenance/v4` ×2, `shift-planning/v1` ×1), und listet die fehlenden Cache-Dateien. Sie liest `BAHAMUT_RATIONALE_CACHE` und `Llm__Model` (oder `--cache=verzeichnis`, `--model=tag`; Standard `rationale-cache` und `gemma4:26b`). Fehlen Einträge, die Hosts ihre Arbeit beenden lassen (bei Ctrl+C wartet ein Host auf ausstehende Modellaufrufe, bis zu `Llm__ShutdownTimeoutSeconds`, und protokolliert, was er nicht schreiben konnte) und noch einmal abspielen. Jede Änderung am Szenario oder an einer Prompt-Version macht gecachte Texte ungültig; die Prüfung bemerkt das.

Die Prüfung listet auch die **vorgegebenen Antworten** von Ask (Inkrement 27, Prompt `ask/v1`; 50 für das Hauptszenario, 34 für das Methan-Szenario): jede vorgegebene Frage zu jeder Zeile, die die Aktivitätsspalte am Ende des Laufs anbietet. Der Schlüssel einer Antwort umfasst die Frage und den Text der Belege, einschließlich der Begründungstexte der Agenten; der Kernel spielt also mit den Texten, die der Cache enthält, und die Antworten kommen danach: `dotnet run --project src/Bahamut.Web -- --fill-answers [--scenario=name]` schreibt die fehlenden mit dem Modell (etwa 15 s; Exit-Code 2, wenn eine Antwort die Belegprüfung nicht bestanden hat und nicht gecacht wurde). `scripts/demo.sh prerun` macht beides. Freie Fragen werden gecacht, wenn sie gestellt werden, sind aber nie erforderlich. Der Timeout von Ask ist `Ask__TimeoutSeconds` (Standard 8) im Web-Host, der dieselben `Llm`-Einstellungen liest (`src/Bahamut.Web/appsettings.json`).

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

`node scripts/stage-run.mjs` spielt die Akte 2–5 in Headless-Chrome im Leitstand so, wie der Präsentator es tut (Start, einmal Continue, um Akt 3 aufzudecken, und einmal, um weiterzumachen, Freigabe am Gate des Safety Officers, Warten auf die Ablehnungswarnung am Chip von Fleet Dispatch, Abschalten am Gate von Akt 5), ohne die Seite zu verlassen; danach schlägt es fehl, wenn nicht jede Begründung im Log und unter „Needs a person“ der Text des Modells ist. Mit `--scenario=methane-section-2` spielt es stattdessen das Reserve-Szenario (Continue an den Pausen bei T+06:00 und T+10:00, Freigabe am Gate bei T+08:00); die Demo muss mit demselben `--scenario` gestartet sein, sonst bricht das Skript direkt nach dem Start mit einem Hinweis ab. Mit `--record=datei.mp4` zeichnet es den Lauf als Fallback-Video auf (1920×1080, etwa drei Minuten, ohne Kommentar); `--shots=verzeichnis` speichert Screenshots des Leitstands bei den Akten 2, 4, 5 und am Ende. Der Lauf prüft während der Akte den Show-Modus (keine Q&A-Bedienelemente) und nach „Show summary“, dass die Q&A-Bedienelemente erscheinen (Inkrement 22a) und dass Ask auf der abgelehnten Reparatur „What was decided, and why?“ mit Modelltext aus dem Cache beantwortet, sichtbar ohne Scrollen (Inkrement 27; `--allow-template` akzeptiert das Template); `--qa-dispatch` disponiert danach zusätzlich truck-a von Hand zurück zum Brecher. Probenablauf und was zu tun ist, wenn etwas schiefgeht: [docs/rehearsal-checklist.md](docs/rehearsal-checklist.md).

### Begründungs-Prompts und Qualität

- **Versionierte Prompts:** Der Begründungs-Prompt jedes Agenten liegt in einer Template-Datei, z. B. `src/Bahamut.Agents/Prompts/safety-risk.prompt.txt` (in die Assembly eingebettet). Der Kopf enthält `name` und `version`; bei jeder Textänderung die Version erhöhen. Ein Test pinnt den Hash jedes veröffentlichten Prompt-Texts, sodass eine Änderung ohne Versionssprung in der CI fehlschlägt.
- **Cache-Schlüssel:** `rationale-cache/{model}-{promptVersion}-{inputHash}.json`. Eine neue Prompt-Version liefert nie Text, der für einen älteren Prompt geschrieben wurde; nach einem Versionssprung das Szenario einmal abspielen und `--check-cache` ausführen.
- **Rubrik** (`RationaleRubric`, deterministisch): höchstens drei Sätze und 90 Wörter; keine Zahlen, Zeiten oder Bezeichner, die nicht in den Fakten stehen; keine Sicherheitsmaßnahmen über die Empfehlung hinaus; keine Anweisungen („should“, „must“); nennt mindestens zwei Signale und verknüpft sie mit einem Hinweis auf ihr Zusammenwirken.
- **Ask (Inkrement 27):** `src/Bahamut.Presentation/Prompts/ask.prompt.txt` (`ask/v1`, wie die anderen festgeschrieben) über die ausgewählte Ausgabe, ihre eigene Erklärung (die Begründung eines Agenten oder eine Regel der Sicherheitsschicht in Worten), was die Entscheidung eines Menschen darüber bewirkt, und ihre Belegkette in den einfachen Worten des Leitstands, die älteste zuerst (Events zur selben Zeit nach Text sortiert, sodass ein Live-Lauf fragt, was der Kernel abgeleitet hat). Die Antwort muss eine deterministische Belegprüfung bestehen (`AnswerGrounding`, über `LocalEvaluator` ausgeführt), bevor sie angezeigt oder gecacht wird: höchstens vier Sätze und 110 Wörter; jede Zahl, Zeit und jeder Name (Zone, Knoten, Truck, Crew, Lüfter, Agent) steht in den Belegen; keine Anweisungen oder Imperative („you should approve“, „Approve the repair.“); keine Codes, Ids oder Scores. Besteht sie die Prüfung nicht, erscheint die Template-Antwort mit dem Hinweis „the model's answer did not match the evidence“, und nichts wird gecacht.
- **Evaluationsset:** die Empfehlung des Hauptszenarios plus zwei Varianten (starkes seismisches Ereignis ohne Sprengung; alle Signale auf TARP Rot). In der CI laufen aufgezeichnete gemma4:26b-Referenzbegründungen über den `LocalEvaluator` des Agent Framework durch die Rubrik. Gegen das Live-Modell (optional):

```bash
BAHAMUT_LIVE_LLM=1 dotnet test -- --filter-method "*Live_model*" --report-xunit-trx
```

Temperatur 0 und ein fester Seed halten den Wortlaut ähnlich, aber nicht immer byte-gleich zwischen Läufen (beobachtet mit gemma4:26b auf Ollamas MLX-Runner). Erst der Begründungs-Cache macht Bühnenläufe byte-gleich; daher vor einer Vorführung vorab erzeugen.

### Continuous Integration

`.github/workflows/ci.yml` stellt bei jedem Push und Pull Request auf `main` die Pakete wieder her, baut (Release) und führt `dotnet test` auf Microsoft Testing Platform v2 aus, mit dem in `global.json` festgelegten SDK. Der TRX-Report von xUnit wird als Artefakt `test-results` hochgeladen.

Paketversionen stehen nur in `Directory.Packages.props`; `dotnet outdated` sollte nichts zum Aktualisieren melden.

## Leitstand (Web-UI)

`Bahamut.Web` spielt die ganze Show auf einer Seite, http://localhost:5080 (Inkrement 18b, Entscheidung 0006), für ein Browserfenster, das mit 1920×1080 auf den Projektor gespiegelt wird; die Seite scrollt nicht. Ein Hintergrunddienst abonniert `bahamut.>`; alle Zuschauer teilen sich denselben Zustand.

- **Kopfzeile:** Simulationszeit, der Zustand des Simulators (bereit, läuft, pausiert, wartet, beendet), der Lauf, eine Zeile Untertitel (der Untertitel der Karte an einer Pause oder auf wen der Simulator an einem Gate wartet), die Steuerung des Präsentators (Start, Continue – Skip an einem Gate, „Show summary“, sobald die Abschlusskarte da ist, Reset, Tempo ×1/×2/×4), die standortweiten Schalter (Autonomie aus/an, alle Agenten aus/an, nur im Q&A-Modus; siehe „Präsentator-Steuerung“) und der Bus als Punkt (grün: verbunden).
- **Show-Modus und Q&A-Modus (Inkrement 22a):** Während der Akte bietet der Leitstand nur an, was ein Akt braucht: keine standortweiten Schalter, keine Zonenbefehle (ein Klick auf eine Zone wählt sie nur aus, mit durchgezogenem Umriss), den Schalter eines Agenten nur, wenn ein Gate ihn erwartet, und keine Knöpfe auf der Karte eines wartenden Trucks. „Show summary“ schaltet jeden Zuschauer in den Q&A-Modus, der für Fragen alles anbietet (`docs/storyboard.md`, „Q&A · after Show summary“); der nächste Start oder ein Reset kehrt in den Show-Modus zurück.
- **Tastatur:** Leertaste setzt an einer Pause fort (sie überspringt nie ein Gate); R fragt nach einem Reset, ein zweites R setzt zurück, Escape bricht ab; F zeigt oder verbirgt die Zusammenfassung. Tasten, die in ein Formularfeld getippt werden, werden ignoriert.
- **Einfache Sprache (Inkrement 18f):** Der Leitstand spricht zum Management (`docs/storyboard.md`, „On-screen language“): keine Regel-Ids, Event- oder Befehls-Ids, TARP-Ids oder Scores, Risiko als Stufenwort. Eine Sicherheitsregel sagt, was sie bedeutet („runs next to orange section-4“); ihre Id ist ein Tooltip beim Überfahren (`RuleText`, `PlainText`). `/log`, `/inbox` und die Kernel-Tabelle behalten die technischen Texte.
- **Agentenleiste (Inkrement 18g):** ein Chip pro Agent mit dem, was er zuletzt getan hat, in einfachen Worten („Withdraw everyone from section-4“). Ein Chip leuchtet etwa zwei Sekunden auf, wenn eine seiner Ausgaben aufgedeckt wird (im Takt des Aufdeckens; einen dauerhaften „aktiv“-Zustand gibt es nicht). Wenn drei Routenvorschläge eines Agenten für einen Truck in Folge vom Envelope abgelehnt wurden, wird sein Chip orange und warnt „3 proposals rejected in a row“ (eine Genehmigung oder eine Ablehnung für einen anderen Truck beginnt die Zählung von vorn; Haltebefehle zählen nicht). Die Warnung verblasst fünf simulierte Minuten nach der letzten Ablehnung (Inkrement 19), sodass sie in Akt 3 und noch einmal in Akt 5 erscheint. Jeder Chip hat einen neutralen Schalter („Switch off“, „Switch on“, sobald er aus ist); nur der Schalter, den ein Gate des Präsentators erwartet, ist rot und pulsiert.
- **Wer hat was getan (Inkrement 18c):** Jedes Element zeigt seine Herkunft auf dieselbe Weise, auf der Karte, in der Aktivitätsspalte und auf Inbox-Einträgen: ein **Agent** in Violett mit seinem Namen (Sechseck); der **Text des Modells** als violettes Zitat in kursiver Serifenschrift, beschriftet mit „written by `<model>` · prompt `<version>`“ (Template-Text ist schlicht, beschriftet mit „template text, no model“); die **Sicherheitsschicht** neutral mit einem Schild (die Regel-Id steht im Log und in einem Tooltip); ein **Mensch** in Petrol mit seiner Rolle (Safety Officer, Disponent, Präsentator); die **Welt** (Sensoren, Sprengungen, Positionen) gedämpft. Die Empfehlung ist die deterministische Entscheidung des Agenten; nur der Text, der sie erklärt, stammt vom Modell.
- **KPI-Leiste (Inkrement 22):** oben rechts über der Karte fünf Kacheln mit den bisherigen Erfolgskennzahlen des Laufs und denen der Funk-Baseline zur selben Simulationszeit („18 / 60“ Exposition; siehe „Erfolgskennzahlen und die Funk-Baseline“), als Demo-Werte gekennzeichnet. Der Live-Wert ist grün, wo der Lauf mit Agenten besser abschneidet, und rot, wo er schlechter abschneidet; Tooltips sagen, was jede Kachel misst. Ein Szenario, das nicht eingebaut ist, zeigt keine Baseline. Die Leiste zählt jedes Event sofort (nicht im Takt des Aufdeckens) und beginnt mit jedem Lauf von vorn.
- **Karte:** die Minenkarte (siehe unten) auf etwa 70 % der Breite und der ganzen restlichen Höhe, mit einer einzeiligen Legende und dem Akt-Untertitel am unteren Rand.
- **Needs a person:** die offenen Inbox-Einträge (siehe „Safety-Officer-Inbox“) als kurze Karten: die Maßnahme als Titel („Withdraw crew-a from section-4“), eine Zeile zum Warum, höchstens ein Hinweis („Fitter would work 10 h 35 min (limit 10 h)“), der Text des Modells hinter „Why?“ und Approve, Reject oder Dispatch. Eine Karte über eine Person zeigt sie statt des Hinweises als Personen-Chip (Inkrement 22c): Der Schichtplan und die Reparatur in Akt 4 tragen beide „crew-a's fitter ⚠ 10 h 35 min“ (der Hinweis in Worten ist sein Tooltip), und die Reparatur ergänzt „Same person, flagged by Shift Planning“. Das Überfahren eines Chips oder der Figur auf der Karte stellt diese Person in den Fokus: Jeder ihrer Chips und die Figur leuchten auf; ein Klick hält den Fokus bis zum nächsten Klick. Ein Truck, der auf einen Menschen wartet, hat eine Karte, „truck-a waits safely at the decline“, die den Agenten nennt, der ihn angehalten hat; im Show-Modus ohne Knöpfe, im Q&A-Modus mit Approve und Reject der Übergabe oder dem Disponieren von Hand. Effekte, Ids und Beleglinks bleiben auf `/inbox`. Der Eintrag, auf den der Simulator wartet, steht zuerst, mit einem „now“-Etikett, und färbt den Rand der Spalte rot; an einem Gate ist der Kommentar des Skripts eine Zeile, die der Präsentator noch ändern kann. Der Rest folgt, der neueste zuerst (`NeedsAPerson`). Ein Eintrag erscheint erst, wenn das schrittweise Aufdecken das Event dahinter gezeigt hat (Inkrement 19), sodass die Übergabe von truck-a in Akt 3 wie der Rest von Akt 3 auf das Continue des Präsentators wartet; der Eintrag, auf den ein Gate wartet, erscheint immer. Ein Wartungsfenster, über das ein Mensch entscheidet und das mehr als eine Stunde später beginnt, braucht noch keine Entscheidung: Es ist eine stille „later“-Zeile unter den Einträgen (Inkrement 18e), weiterhin ein Vorschlag für einen Menschen. Seit Inkrement 23 ist das Routinefenster zum Schichtwechsel die eigene Buchung von Maintenance; es zeigt daher weder eine Karte noch eine „later“-Zeile, und nur eine Buchung, die das Envelope ablehnt, landet hier.
- **Schritt für Schritt (Inkrement 18e):** Ein simulierter Moment mit mehr als drei Ausgaben von Agenten oder der Sicherheitsschicht (T+12:00 im Hauptszenario, T+06:00 im Methan-Szenario) wird der Reihe nach aufgedeckt, ein Schritt alle 1,5 s, in der Aktivitätsspalte und auf der Karte: Sensor, Sicherheitsschicht, Safety Risk, Empfehlung, jeder Routenvorschlag und sein Urteil. Ein Schichtplan kommt immer einen Schritt vor einem Wartungsfenster desselben Moments (Inkrement 22c): Bei T+15:00 sieht das Publikum, wie Shift Planning den Schlosser markiert und Maintenance dann nach ihm fragt. Nur Präsentation (`RevealQueue`, getaktet von `RevealPump` im Web-Host); die Inbox und die Steuerung des Präsentators bekommen jedes Event sofort, sodass kein Eintrag und kein Gate zurückgehalten wird. `/log` und `/map` folgen demselben Takt.
- **Eine Pause, zwei Akte (Inkrement 18g):** Bei T+12:00 hält das Aufdecken nach der Empfehlung von Safety Risk an. Akt 3 ist ein Kapitel derselben Pause: Die Routen von Fleet Dispatch, die Urteile des Envelope und die Bewegungen des Trucks werden zurückgehalten, bis der Präsentator Continue (oder die Leertaste) drückt; das deckt sie Schritt für Schritt mit dem Untertitel von Akt 3 auf, während der Simulator pausiert bleibt, und das nächste Continue lässt die Simulation weiterlaufen. Jeder Druck zeigt etwas Neues. Alles andere (Gates, die Inbox, ein Kill-Switch) läuft an einem zurückgehaltenen Kapitel vorbei.
- **Abschlusskarte (Inkremente 18e, 18f):** Die Abschlusskarte des Skripts lässt „Show summary“ in der Kopfzeile erscheinen (es pulsiert); drückt der Präsentator darauf (oder F), überdecken die fünf Kernsätze der Show die Karte (`docs/storyboard.md`). Die Uhr läuft dahinter weiter. Ein Klick auf die Karte oder erneut auf den Knopf blendet sie aus. Sie gilt nur für die Seite: Die Show ist ein Fenster, das auf den Projektor gespiegelt wird.
- **Agentenaktivität:** Ausgaben der Agenten, Events der Sicherheitsschicht (Sperren, Halts und ihre Aufhebung, Urteile des Envelope), Handlungen von Menschen (Entscheidungen, Disponieren von Hand, Kill-Switches, Befehle wie „safety officer · Stop work in section-3“) und Markscheider-Berichte (die falschen Daten in Akt 5, beschriftet mit „survey“), das Neueste zuerst, je eine Zeile in einfachen Worten („Safety Risk · section-4 is orange: blast, fan and seismic event together“). Eine lange Zeile bricht in eine zweite um (Inkrement 22a). Ein Routenvorschlag und das Urteil des Envelope sind eine Zeile („Route via the ramp: rejected, runs next to orange section-4“), vervollständigt, wenn das Urteil eintrifft; ebenso die Buchung eines Agenten und ihr Urteil („Maintenance · Booked: service fan-4b at the shift change“, Inkrement 23). Die ausgewählte Zeile zeigt zusätzlich die Begründung des Agenten als Modelltext und „builds on“: die Ausgaben von Agenten, Sicherheitsschicht und Menschen, die sie als Beleg nennt, und wie viele Events der Welt. Sensorwerte, Flottentelemetrie, Events der Welt (die Karte zeigt sie), der Status des Simulators und der genehmigte Befehl neben dem Urteil des Envelope bleiben im Log (`ActivityStream`).
- **Belegkette:** Ein Klick auf einen Aktivitätseintrag oder auf den Kopf eines Eintrags unter „Needs a person“ wählt ihn aus (ein weiterer Klick oder „Clear selection“ hebt die Auswahl auf). Die Spalte hebt die Ausgaben hervor, auf denen er aufbaut; die Karte zeigt ihre Callouts und Urteile, umrandet die betroffenen Zonen, markiert die Events der Welt dahinter und nennt diese in einer Zeile am unteren Rand (`FeedFocus.ChainOf`). Die Entscheidung eines Menschen baut auf dem Eintrag auf, über den sie entschieden hat (Inkrement 27).
- **Buchung stornieren (Inkrement 23, nur im Q&A-Modus):** Eine ausgewählte Buchung von Maintenance bietet **Cancel booking** mit einer Bestätigung an. Das sendet das `human.command` (`cancel-booking`) des Safety Officers; die Buchung entfällt, der Callout des Lüfters sagt „booking cancelled by the safety officer“, und die Lüfter-Kachel zeigt wieder den erwarteten Ausfall des Lüfters. Fragt man danach, hat Ask eigene Vorgaben („Why did the agent book this?“, „What happens if a person cancels it?“).
- **Das Modell fragen (Inkrement 27, nur im Q&A-Modus):** Der ausgewählte Aktivitätseintrag (eine Karte wählt ihren Eintrag mit aus) bietet zwei oder drei vorgegebene Fragen für seine Art von Ausgabe („Why this level?“, „Why was this needed?“, „What happens if a person approves?“) und ein Fragefeld. Das lokale Modell antwortet nur aus der Belegkette dieses Eintrags, die hervorgehoben bleibt, solange die Antwort offen ist; „Asking the model...“, während es wartet (höchstens 8 s). Die Antwort ist beschriftet mit „model text · `<model>` · from N pieces of evidence“; ohne Modell (`--no-llm`), bei einem Fehler oder einem Timeout ist sie die Belegkette in einfachen Worten, beschriftet mit „template“; eine Antwort, die von den Belegen abweicht, zeigt dieses Template mit „the model's answer did not match the evidence“. Fragen veröffentlicht nichts und entscheidet nichts. Vorgegebene Antworten kommen aus dem Cache (siehe „Begründungen vorab erzeugen“).
- **Navigation:** nur Leitstand und Log. `/map`, `/inbox` und `/panel` funktionieren weiterhin als Rückfall; die Show nutzt sie nicht.

### Log

http://localhost:5080/log listet jedes Bus-Event, für Audit und technische Rückfragen; es ist nicht Teil der Show.

- **Zeilen:** Simulationszeit, Quelle, Subject und ein Kurztext (dieselben Texte wie in der Kernel-Tabelle), das Neueste oben. Farben markieren, was Aufmerksamkeit braucht: Rot für Sperren, Halts, Risiko ab Orange, Empfehlungen und Kill-Switches; Orange für Ablehnungen, markierte Schichtpläne und angehaltene Trucks; Gelb für Entscheidungen von Menschen und gelbes Risiko. Einträge, über die nur ein Mensch entscheiden darf, tragen das Abzeichen „needs a person“.
- **Aufklappen:** Ein Klick auf eine Zeile mit ▸ zeigt die Begründung (mit Modell und Prompt-Version) und die Ids der Belege.
- **Agenten:** ein Chip pro Agent mit seinen Ausgaben und der letzten Zeit; der Agent, der zuletzt veröffentlicht hat, ist hervorgehoben, ein abgeschalteter Agent ist markiert.
- **Filter:** „Hide sensor noise“ blendet Sensorwerte und Flottenpositionen aus; ein Quellenfilter zeigt nur eine Komponente.
- **Uhr:** Die Ticks der simulierten Uhr (`sim.tick`, jede simulierte Minute) bewegen die Zeit im Kopf jeder Seite, erscheinen aber nicht als Zeilen.
- **Läufe:** Ein neuer Szenariolauf (sein erstes Event, `sim-0001`) leert das Log, die Karte, die Inbox und die Aktivitätsspalte. Die UI zeigt nur Events, die seit ihrem Start eingetroffen sind; sie also vor dem Szenario starten. Die UI verbindet sich selbst neu mit dem Bus.

### Minenkarte

Die Karte im Leitstand (auch allein unter http://localhost:5080/map, Entscheidung 0006) zeichnet die Mine als schematischen Plan, nicht maßstäblich: den Brecher an der Oberfläche, den Decline, die Sektionen 1–4 auf der Sohle und die Rampe darunter, mit den festen Straßen dazwischen.

- **Zonen** in ihrer TARP-Farbe mit Stufe und seit wann („orange since T+00:12:00“); kein Score, weil Safety Risk nur Stufenwechsel meldet und ein Score veraltet sein könnte (der Feed listet jeden gemeldeten Score mit seiner Zeit); eine gesperrte Zone ist schraffiert und zeigt den Grund der Sperre; „HALT“ markiert eine Zone, in der der Exclusion Zone Controller autonome Fahrzeuge angehalten hat.
- **Trucks** fahren entlang der Straßen (◆ autonom, ● bemannt; Inkrement 18d): Der Ort eines fahrenden Trucks ergibt sich aus seiner Route, dem Tempo (200 m/min) und der Simulationszeit, sodass ihn jeder Uhr-Tick weiterbewegt und ein kurzer Übergang den Schritt glättet (`TruckMotion`). Zwei Trucks auf einer Straße fahren nebeneinander. Ein Truck, der nicht fährt, steht in den Plätzen seines Knotens. Ein stehender Truck (angehalten oder wartend auf manuelle Disposition) ist mit „STOP“ markiert. Bemannte Trucks sind Hintergrund (Inkrement 18e): gedämpft gezeichnet, ohne eigenen Auftritt. Die Route, die ein Truck fährt, ist gestrichelt; auf `/map` nennt eine Seitenleiste außerdem sein Ziel und seine Ladezone.
- **Crews** mit ihrer Kopfzahl in der Zone, in der sie sind; eine abgezogene Crew geht zu ihrer Sammelzone.
- **Personen (Inkrement 22c):** Eine Person, die für die Geschichte wichtig ist, ist eine kleine Figur links vom Namen ihrer Crew und geht mit der Crew; heute ist das der Schlosser (die Qualifikation, die Wartungsarbeit braucht), also hat nur crew-a eine. Markiert ein Schichtplan sie, wird die Figur orange mit einem Warnzeichen, „⚠ 10 h 35 min“. Ein vorgezogenes Wartungsfenster zieht eine gestrichelte Agentenlinie von seinem Callout zu der Person, die es braucht, „needs this fitter“, von seinem Aufdecken an, bis ein Mensch darüber entscheidet (`PersonFigure`, `PersonLine`, `People`). Die Figur heißt „crew-a's fitter“, nie nach der Personen-Id.
- **Zonenbefehle eines Menschen (Inkrement 21):** Im Leitstand öffnet ein Klick auf eine Zone ihre Aktionen: **Stop work** (oder **Resume work**, sobald ein Mensch sie gestoppt hat) und **Evacuate** (wenn dort Menschen arbeiten), jeweils mit Bestätigung. Stop work sperrt die Zone („stop-work by safety-officer“) und hält autonome Fahrzeuge dort an, bis ein Mensch die Arbeit wieder aufnimmt (Regel X7); Evakuieren zieht ihre Crews zur Sammelzone ab, wie es ein genehmigter Abzug tut. Ein erneuter Klick auf die Zone oder × schließt die Aktionen.
- **Events werden einmal animiert** (anhand der Event-Id): ein Ring für eine Sprengung, eine Welle für ein seismisches Ereignis, ein wackelnder Lüfter für steigende Vibration, eine Anzeige gegen den Methan-Grenzwert für einen Gasmesswert. Sie bleiben eine simulierte Minute. Zonenfarben gehen in eine neue Stufe über, die Schraffur einer Sperre blendet ein, und ein Halt bekommt ein Stoppschild.
- **Akt-Untertitel** am unteren Rand: eine Zeile aus dem Skript (die Notiz einer Pause oder ein `caption:`-Schritt), die sagt, was gerade geschieht, bis zur nächsten (siehe „Untertitel im Szenario“).
- **Vorgeschlagene Routen und Urteile:** Jede Route, die Fleet Dispatch (violett) oder der Disponent (petrol) vorschlägt, wird mit dem Urteil des Envelope auf einem Abzeichen an der Route gezeichnet, an der ersten freien Stelle von der Mitte ihres längsten Abschnitts nach außen (Inkrement 19: Abzeichen halten Abstand voneinander, von Callouts, Zonen sowie Brecher und Decline, `MapLayout.BadgePoints`): gestrichelt, solange sie wartet, „✓ approved“ (durchgezogen) oder die verletzte Regel in Worten, „✗ next to orange zone“ (rot; die Regel-Ids sind ein Tooltip). „Der Agent schlägt vor, die Sicherheitsschicht entscheidet“ als Bild. Nach fünf simulierten Minuten verschwindet das Abzeichen, und eine genehmigte Route weicht der eigenen Route des Trucks; eine abgelehnte Route bleibt verblasst. Das Überfahren einer Route zeigt ihr Abzeichen wieder.
- **Agenten-Callouts** an dem Objekt, das sie betreffen: die Stufe von Safety Risk über der Zone (kein Score), mit gestrichelten Linien von den fusionierten Belegen (seismisches Ereignis S, Lüftervibration F, Gas G, Sprengung B, Crew P) zum Callout; ein Markscheider-Bericht ist die Marke Q an seiner Zone (angezeigt, wenn eine ausgewählte Route darauf aufbaut, Inkrement 18g); Wartungsfenster unter der Zone des Geräts („booked for the shift change“, sobald das Envelope das Fenster von Maintenance gebucht hat, Inkrement 23; „repair now, needs a fitter“, wenn vorgezogen; „repair rejected by the safety officer“, sobald ein Mensch entschieden hat, Inkrement 18e; „booking cancelled by the safety officer“); Schichtpläne unter der Zone, in die die Crew wechselt (ein markierter Schichtplan mit seinem Hinweis, „fitter would work 10 h 35 min“). Ein neuerer Callout ersetzt den älteren seiner Art (pro Zone, pro Crew). Callouts verblassen nach fünf simulierten Minuten (sie bleiben, solange der Simulator pausiert oder wartet) und kehren zurück, wenn die Zone überfahren oder der Eintrag ausgewählt wird (`MapCallout`, `RouteProposal`).
- Ein neuer Szenariolauf leert die Karte, wie den Feed.

### Untertitel im Szenario

Der Akt-Untertitel am unteren Rand der Karte kommt aus der Szenariodatei (Inkrement 18d): die `note` jeder Pause und `caption:`-Schritte für Momente ohne Pause. Im Hauptszenario sind es die Kernsätze aus [docs/storyboard.md](docs/storyboard.md), einer pro Akt plus der Prolog (Inkrement 18e). Die Akte 2 und 3 geschehen beide bei T+12:00 und teilen sich eine Pause (Inkrement 18g): Der Untertitel von Akt 3 ist ein Kapitel, ein Untertitel-Schritt mit `holds` direkt nach der Pause zur selben Zeit:

```yaml
  - at: "T+12:00"
    caption: "Act 3: agents may move trucks within guard rails; people move people"
    holds: [fleet-dispatch, safety-envelope, fleet-sim]
```

Der Simulator veröffentlicht ein Kapitel zusammen mit seiner Pause; der Leitstand hält es, mit den Ausgaben der genannten Quellen zu dieser Zeit, bis zum nächsten Continue des Präsentators zurück (siehe „Eine Pause, zwei Akte“ oben). Ohne Continue (`--no-pause`) gibt der nächste Moment es frei. Ein Untertitel-Schritt hat nichts außer `at`, `caption` und optional `holds`; ein Untertitel bleibt bis zum nächsten stehen und passt in 70 Zeichen (ein Test prüft beide Szenariodateien). Ein `endCard:`-Schritt (eine Liste von Zeilen, sonst nichts) liefert die Abschlusskarte, die der Präsentator mit „Show summary“ zeigt (Inkrement 18f); das Hauptszenario hat eine bei T+23:00 mit den fünf Kernsätzen. Sie zählt für die Uhr nicht als geskripteter Schritt, sodass die Uhr weiterhin eine Stunde nach T+20:30 läuft. Nur der Live-Simulator veröffentlicht Untertitel und die Abschlusskarte (`sim.caption`, Ids `caption-0001` usw.); der Demo-Kernel spielt sie nie, und gehostete Komponenten sehen sie nie, sie ändern also keine Entscheidung, keine `sim-`-Id und kein Golden Log. Die eingebauten Szenarien im Code haben keine Untertitel.

### Safety-Officer-Inbox

„Needs a person“ im Leitstand listet jeden offenen Eintrag, über den nur ein Mensch entscheiden darf (`human-decision`). http://localhost:5080/inbox zeigt dieselben Einträge, den ältesten zuerst, mit Kommentaren, Beleglinks und den entschiedenen Einträgen.

- **Jeder Eintrag** zeigt den Agenten, der ihn erzeugt hat (oder `fleet-sim` bei einem Dispatch-Eintrag), seine Art, TARP-Stufe, Zusammenfassung, markierte Verstöße und die Begründung als Modelltext. Ein Wartungsfenster nennt die Qualifikation, die seine Arbeit braucht, und zeigt die neuesten Ermüdungshinweise von Shift Planning zu Personen mit dieser Qualifikation in der Crew, die in der Zone gearbeitet hat (Inkrement 18e): Die Reparatur von fan-4b braucht einen Schlosser, und der einzige Schlosser käme auf 10 h 35 min. Die Inbox verbindet beides; dafür wurde kein Agent geändert. Beide Einträge tragen dieselbe Person (`InboxItem.Person`, Inkrement 22c), und die Reparatur sagt, dass es dieselbe Person ist, die Shift Planning markiert hat (`SamePerson`). Auf `/inbox` listet er außerdem seine Belege (jede Id verlinkt ins Log), und „Ask“ öffnet das Log beim Eintrag mit hervorgehobener Belegkette; es veröffentlicht nichts und ruft kein Modell auf.
- **Dispatch-truck-Einträge** (Entscheidung 0012): Jeder autonome Truck, der in manueller Disposition wartet (nach dem Kill-Switch oder nach einer Freigabe von „Manual dispatch“), bekommt einen Eintrag mit einer Route pro Ziel (die anderen Ladezonen und zurück zum Brecher, jeweils die kürzeste), vorab mit den eigenen Regeln des Envelope auf dessen Eingaben bewertet (Inkrement 22a, `RouteCheck`): erlaubte Routen zuerst und vorausgewählt, gesperrte ausgegraut mit dem Grund („runs next to orange section-4“). Ohne erlaubte Route sagt der Eintrag „No safe route right now: truck-c waits“. „Dispatch“ veröffentlicht einen Befehl eines Menschen (`fleet.cmd.proposed`, vorgeschlagen von `controller`), mit der Zeit des Simulators; das Safety Envelope bewertet ihn trotzdem. Eine Ablehnung (die Mine hat sich inzwischen geändert) öffnet den Eintrag wieder, mit den verletzten Regeln; erledigt ist der Eintrag, wenn der Truck meldet, dass er den Befehl fährt. Nach Akt 5 darf `truck-a` (am Decline) nur zurück zum Brecher, und `truck-c` (am Brecher) hat keine sichere Route; ihre Übergabe-Einträge werden durch diese ersetzt. Im Leitstand ist das Disponieren ein Q&A-Bedienelement.
- **Approve / Reject** (auf `/inbox` mit optionalem Kommentar) veröffentlicht ein `human.decision` (`inbox-<eintrags-id>`, Rolle `safety-officer`) mit der aktuellen Zeit des Simulators; ein zweiter Klick oder ein anderer Browser kann es nicht noch einmal senden. Der Eintrag verlässt die offene Liste, wenn seine Entscheidung vom Bus zurückkommt oder ein neueres Wartungsfenster ihn ersetzt.
- **Was eine Entscheidung bewirkt**, steht auf jedem Eintrag:

| Eintrag | Approve | Reject |
| --- | --- | --- |
| Crew abziehen (`risk.recommendation`) | Die Crews in der Zone werden zur Sammelzone abgezogen | Protokolliert; Safety Risk empfiehlt auf dieser Stufe nicht erneut |
| Manuelle Disposition (`fleet.recommendation`) | Der Truck hält an Ort und Stelle in manueller Disposition und erscheint als Dispatch-truck-Eintrag | Nur protokolliert |
| Wartungsfenster (`maint.window.proposed` mit `human-decision`: die vorgezogene Reparatur oder eine Buchung, die das Envelope abgelehnt hat) | Protokolliert; zählt als geplante Ausfallzeit des Lüfters und ersetzt die Buchung | Protokolliert; die Buchung bleibt bestehen |
| Schichtplan (`shift.roster.proposed`) | Nur protokolliert; markierte Verstöße bleiben dokumentiert | Nur protokolliert |
| Truck disponieren (`fleet.state` in manueller Disposition) | Dispatch: ein Befehl eines Menschen auf der gewählten Route, vom Envelope bewertet, von der Flotte gefahren | – (der Truck wartet) |

- Während der Simulator an einem Gate wartet, ist der erwartete Eintrag hervorgehoben; auf `/inbox` nennt ein Banner außerdem die Zeit, die die Entscheidung tragen wird. Das Gate sagt auch, was das Skript entscheiden würde (`sim.status`, Inkrement 18e): Dieser Knopf pulsiert, und der Kommentar des Skripts wird im Kommentarfeld angeboten, das der Leitstand nur an einem Gate zeigt. Der Mensch entscheidet trotzdem selbst.

### Präsentator-Steuerung

Kopfzeile und Agentenleiste des Leitstands steuern die Show, wenn der Simulator mit `--live-panel` gestartet ist (Entscheidung 0009); mit `--live-inbox` dazu entscheidet der Safety Officer unter „Needs a person“. http://localhost:5080/panel bietet dieselbe Steuerung auf einer eigenen Seite, als Rückfall.

- **Szenario:** Start spielt einen Lauf (auch, während die Uhr nach einem beendeten Skript noch weiterläuft), Continue setzt an einer Pause fort (an einem Gate überspringt es, ohne etwas zu entscheiden), Reset bricht den Lauf ab; Tempo ×1, ×2 oder ×4. Enter in der Konsole des Simulators wirkt weiterhin als Continue.
- **Continue bei T+12:00 (Inkrement 18g):** Der erste Druck deckt Akt 3 im Leitstand auf und sendet nichts an den Simulator; der zweite setzt den Simulator fort.
- **Waiting for:** An einem Gate nennt die Kopfzeile, was das Skript erwartet. Das eigene Gate des Präsentators ist der Kill-Switch von Dispatch (T+20:30); der Schalter von Fleet Dispatch ist rot und pulsiert. Der Safety Officer hat in Akt 4 zwei Gates: den Abzug bei T+15:00 freigeben, die Reparatur bei T+16:00 ablehnen; der erwartete Eintrag pulsiert unter „Needs a person“, ebenso der Knopf, den das Skript erwartet.
- **Kill-Switches** („Switch off“ auf dem Chip jedes Agenten): dieselben Nachrichten, die das Skript sendet, mit der Zeit des Simulators. Sie wirken jederzeit, nicht nur an einem Gate.
- **Standortweite Schalter (Inkrement 21):** **Autonomy off** in der Kopfzeile hält jeden autonomen Truck in manueller Disposition an (Menschen disponieren sie unter „Needs a person“); **Autonomy on** gibt die Trucks, die nur deshalb warteten, an Fleet Dispatch zurück. **All agents off** schaltet jeden Agenten auf einmal ab (jeder Chip sagt „all agents off“, und sein eigener Schalter ist deaktiviert); **All agents on** schaltet sie wieder ein, außer einem, der für sich abgeschaltet wurde. Jeder fragt nach einer Bestätigung und wird als `human.command` des Disponenten gesendet, während ein Lauf läuft. Sie gehören nicht zur geprobten Show und erscheinen nur im Q&A-Modus, nach „Show summary“ (Entscheidung 0015, Inkrement 22a).
- Agenten- und Safety-Hosts beginnen jeden Lauf von vorn, Start spielt das Szenario also erneut, ohne etwas neu zu starten.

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

Szenarien deklarieren Trucks unter `trucks:` (`id`, `type`: `autonomous` oder `manned`, Startknoten `start`, Ladezone `loadingPoint`, optional `parked: true`). Jeder startet zu Szenariobeginn auf der kürzesten Route zu seiner Ladezone. Ein geparkter Truck (Inkrement 18g) wartet im Leerlauf an seinem Start, bis seine Ladezone öffnet; sein Startzustand kommt nach den anderen Start-Events mit eigener Id (`parked-0001`), sodass ein zusätzlicher keine `sim-`-Id verschiebt. Im Hauptszenario ist `truck-c` (autonom) am Brecher geparkt, Ladezone section-3. Der `FleetSimulator` fährt die Trucks mit 200 m/min, aktualisiert die Positionen bei jedem eintreffenden Event und veröffentlicht `fleet.state` bei jeder Änderung. Er führt nur `fleet.cmd.approved` aus (wenn die Route dort beginnt, wo der Truck steht, den Straßen folgt und der Truck nicht angehalten ist), `fleet.halt` (hält autonome Trucks in der Zone an) und `fleet.halt.lifted` (diese Trucks warten danach im Leerlauf oder wieder in manueller Disposition, wenn sie Menschen gehören). Vorschläge werden nie ausgeführt. Eine genehmigte Route, die in einer Ladezone endet, wird zur neuen `loadingPoint` des Trucks (nach der Umplanung in Akt 3 meldet `truck-a` section-2); Haltebefehle behalten sie.

## Safety Envelope

Agenten schlagen vor, das Envelope entscheidet. Es liest `zone.lock`, `risk.zone`, `crew.position` und `fleet.state` und prüft jedes `fleet.cmd.proposed` sowie jedes Wartungsfenster, das ein Agent selbst buchen will (`maint.window.proposed` mit dem Entscheidungstyp `autonomous`, Inkrement 23). E1–E3 und E7 gelten für die Knoten, die ein Truck befahren würde (seine Route ohne den Start), sodass ein Truck eine Zone, die um ihn herum gefährlich geworden ist, immer verlassen darf.

| Regel | Prüfung |
| --- | --- |
| E1 | Keine Route durch eine gesperrte Zone (alle Trucks) |
| E2 | Kein autonomer Truck in eine Zone ab Orange |
| E3 | Keine autonome Route durch eine Zone, die an eine Zone ab Orange grenzt (Demo-Regel; trifft `section-5-ramp`) |
| E4 | Fail-safe: ablehnen, wenn der Truck unbekannt ist, die Route nicht beim Truck beginnt, den Straßengraphen verlässt oder noch keine Risikobewertung eingetroffen ist. Außerdem jede Route ablehnen, die ein autonomer Truck fahren würde (gleich, wer sie vorschlägt), solange Safety Risk abgeschaltet ist oder seit mehr als zwei Uhr-Ticks kein Lebenszeichen gegeben hat (Inkrement 20); ein Haltebefehl und bemannte Trucks kommen durch, und der nächste Heartbeat von Safety Risk stellt die normale Bewertung wieder her |
| E5 | Das Envelope fährt nie selbst: Es veröffentlicht `envelope.verdict` (mit jeder verletzten Regel) und nur bei Genehmigung den vorgeschlagenen Befehl unverändert auf `fleet.cmd.approved` |
| E6 | Kill-Switch: Jeder Vorschlag eines Agenten mit betätigtem Kill-Switch wird abgelehnt (verwirft auch Vorschläge, die noch unterwegs sind); `resume` hebt das auf. „All agents off“ eines Menschen tut dasselbe für jeden Agenten (Inkrement 21), und E4 misstraut dann sofort den Stufen von Safety Risk; das Disponieren von Hand durch einen Menschen wird nie abgeschaltet |
| E7 | Keine autonome Route in eine Zone mit Menschen (die letzte `crew.position` jeder Crew, Kopfzahl über null; Inkrement 19). Bemannte Trucks sind nicht betroffen; ein Haltebefehl oder eine Route aus der Zone hinaus kommt durch |
| E8 | Keine Buchung in einer gesperrten Zone (Inkrement 23) |
| E9 | Keine Buchung in einer Zone ab Orange |
| E10 | Keine Buchung, während während des Fensters Menschen in der Zone sind: Eine Crew, die jetzt dort ist, zählt bis zum Ende ihrer Schicht (`ShiftCalendar`), sodass ein Fenster zum Schichtwechsel durchkommt; der Schichtplan der nächsten Schicht ist nicht bekannt |

Eine Buchung wird nach E6 (ihr Agent ist abgeschaltet) und E4 (keine oder nicht vertrauenswürdige Risikostufen, eine unbekannte Zone) bewertet. Das Envelope veröffentlicht `envelope.maint.verdict` und nur bei Genehmigung das Fenster unverändert auf `maint.window.booked`. Fenster, über die ein Mensch entscheidet, gehen das Envelope nichts an.

Der Exclusion Zone Controller ergänzt eine Absicherung zur Laufzeit (Regel **X6**, Inkrement 19): Sind Menschen und ein autonomer Truck in derselben Zone, hält er autonome Fahrzeuge dort einmal an und hebt den Halt auf, sobald die Zone keine Menschen mehr hat (X5). In beiden Szenarien muss er nie eingreifen; ein Test spielt beide mit den Ticks der Uhr und prüft, dass nie ein autonomer Truck in einer Zone mit Menschen ist.

Ein **Arbeitsstopp** eines Menschen (Regel **X7**, Inkrement 21) sperrt die Zone und hält autonome Fahrzeuge dort an; nur die Wiederaufnahme der Arbeit durch einen Menschen gibt sie frei, nicht das Ende des Wiederbetretens-Fensters nach einer Sprengung und nicht sinkendes Methan (Entscheidung 0015). Das Envelope übernimmt Sperren nur vom Exclusion Zone Controller, und die Flotte übernimmt das Aufheben eines Halts nur von ihm, sodass nichts, was ein Agent veröffentlicht, eine Zone öffnen kann, die ein Mensch geschlossen hat.

**Startpläne bleiben** (mit dem Benutzer entschieden, 2026-11-19): Die anfänglichen Routen eines Szenarios sind der Schichtplan, der vor der Schicht gemacht wurde, und werden nicht bewertet. In beiden Szenarien startet `truck-a` in Richtung einer Zone mit Menschen (section-4 mit crew-a; section-2 mit crew-c im Methan-Szenario) und wird umgeplant, bevor er ankommt (T+12:00, T+06:00). Fleet Dispatch plant um, wenn eine Crew in eine Zone auf der Route eines Trucks *wechselt*, und wählt nie eine Zone mit Menschen als Ziel.

Zonen, die nie auf `risk.zone` gemeldet wurden, gelten als grün, weil Safety Risk nur bei Stufenwechseln veröffentlicht; E4 stellt sicher, dass dieser Feed begonnen hat. Im Kernel läuft das Envelope nach dem Exclusion Zone Controller. Eine Route aus einem einzigen Knoten ist ein Haltebefehl: Sie befährt keine Zone, daher kann nur E4 sie ablehnen.

## Menschliche Entscheidungen

Empfehlungen, die einen Menschen brauchen, sind `human-decision`-Einträge; die Antwort ist ein `human.decision`-Event (`recommendationId`, `outcome`: `approved` oder `rejected`, `role`, `comment`). In Szenarien vertritt ein `decision:`-Schritt den Safety Officer:

```yaml
  - at: "T+15:00"
    decision: approved
    recommendation: rec-section-4-orange-sim-0007
    role: safety-officer
```

Das Hauptszenario hat einen zweiten bei T+16:00, eine Ablehnung der vorgezogenen Reparatur (Inkrement 18e); nichts in der Welt reagiert darauf. Nur die simulierte Welt handelt nach einer Entscheidung: `CrewSimulator` zieht jede Crew in der Zone der Empfehlung zur Sammelzone ab (section-1, am Decline), sonst zur nächsten offenen Zone, jeweils nur, wenn sie erreichbar ist, ohne eine gesperrte oder orange Zone zu betreten. Ohne Freigabe bewegt sich nichts. Nach einer Ablehnung empfiehlt Safety Risk für diese Zone auf dieser Stufe nicht erneut, nur bei einer Eskalation (Entscheidung 0004). Live kann der Safety Officer stattdessen in der Inbox entscheiden (Entscheidung 0008): Mit `--live-inbox` veröffentlicht der Simulator geskriptete `decision:`-Schritte nicht, sondern wartet zu ihrer Zeit (ein Gate, gemeldet auf `sim.status`), bis die Inbox entscheidet; Enter überspringt das Gate, dann wird nichts entschieden. Die Inbox versieht ihre Entscheidung mit dieser Zeit, sodass eine Freigabe am Gate genau den Lauf des Kernels ergibt und den Begründungs-Cache trifft. Ohne den Schalter entscheidet das Skript, wie bisher. Die Schritte des Präsentators folgen mit `--live-panel` (Inkrement 13).

## Wartung

`MaintenanceAgent` (L3, Version 0.3.0) nutzt dieselben Signale wie Safety Risk auf andere Weise. Steigende Vibration an einem Lüfter **bucht** selbst ein zweistündiges Fenster zum nächsten Schichtwechsel (Inkrement 23; Schichten beginnen alle 8 simulierten Stunden ab T+00:00): der Routine-Termin, wenn dort niemand arbeitet. Er bucht, sobald Safety Risk die Zone des Lüfters bewertet hat, damit das Envelope die Stufe kennt, nach der es urteilt; das Envelope prüft die Buchung (E4, E6, E8–E10) und bucht sie. Lehnt das Envelope sie ab, geht dasselbe Fenster stattdessen an einen Menschen. Ein Mensch kann eine Buchung im Q&A-Modus stornieren (`human.command` `cancel-booking` mit der Id des Fensters, Entscheidung 0015); der Agent schlägt dann für diesen Lüfter in diesem Lauf nichts mehr vor. Ist die Zone des Lüfters auf Orange oder höher und niemand darin, steht die Produktion dort ohnehin still, also schlägt der Agent vor, das Fenster auf jetzt vorzuziehen, einmal pro Lüfter: Das bleibt ein `human-decision`-Vorschlag (Wartung in einer orangen Zone braucht eine Freigabe zum Wiederbetreten); genehmigt, ersetzt er die Buchung (`supersedes`), abgelehnt, bleibt die Buchung bestehen. Der Agent prüft bei jedem Vibrations-, `risk.zone`- und `crew.position`-Event neu. Die Begründung kommt aus `Prompts/maintenance.prompt.txt` (v4: sagt, wer entscheidet, der Agent mit der Prüfung der Sicherheitsschicht oder ein Mensch; seit Inkrement 27a nennt sie das Fenster, das sie ersetzt, in Worten statt mit seiner Id, und sagt, warum das Fenster auf seinen Zeitpunkt fällt). Jedes Fenster nennt, wer die Arbeit machen muss (`requiredQualification`; Arbeit an Lüftern braucht einen Schlosser, Inkrement 18e), sodass die Inbox die Hinweise von Shift Planning zu diesen Personen daneben zeigen kann. Im Hauptszenario ist das der Konflikt von Akt 4: Die vorgezogene Reparatur braucht den Schlosser, den Shift Planning gerade markiert hat, und der Safety Officer lehnt sie bei T+16:00 ab.

## Schichtplanung

`ShiftPlanningAgent` (L2) reagiert, wenn eine Crew eine Zone ab Orange verlässt (ein Abzug). Er schlägt vor, wo die Crew bis zum nächsten Schichtwechsel arbeitet (`ShiftCalendar`: 8-Stunden-Schichten ab T+00:00): die nächste offene Abbausektion, nicht gesperrt, unter Orange, ohne autonomen Truck darin oder auf dem Weg dorthin. Für jede Person rechnet er die bis dahin geleisteten Stunden hoch (Stunden zu Szenariobeginn aus der `members:`-Liste des Szenarios plus die Zeit, seit die Crew zum ersten Mal gesehen wurde) und markiert alle über 10 Stunden. Hinweise lauten in Stunden und ganzen Minuten, „would work 10 h 35 min“ (`SimClock.Hours`); die Payload behält die Zahl (`projectedHours: 10.58`). Seit Inkrement 24 (Version 0.2.0) markiert er außerdem Qualifikationen, die der Schicht fehlen, mit demselben Gewicht wie die Ermüdung (`skillGaps` in der Payload, auch in `violations`): Die Sektion, in die die Crew eingeteilt wird, braucht einen Steiger (aus dieser Crew oder einer Crew, die dort schon arbeitet), und ein ausfallender Lüfter (steigende Vibration) braucht jemanden in der Schicht, der Schlosser ist, die Qualifikation, die Arbeit an Lüftern braucht. Es zählt nur, ob jemand mit der Qualifikation in der Schicht ist, nicht seine Stunden, sodass der Konflikt von Akt 4 weiterhin der Mensch sieht. Im Methan-Szenario lautet der Schichtplan für crew-c „flags: no fitter on shift“ (Karte: „No fitter on shift for failing fan-2a“). Die Demo hat keine Elektroarbeiten, daher gibt es keine Regel für Elektriker. Ausgabe: `shift.roster.proposed` (`ShiftRosterProposal`, `human-decision`) mit einer Begründung aus `Prompts/shift-planning.prompt.txt`.

## Fleet Dispatch

`FleetDispatchAgent` (L3) reagiert auf `risk.zone` ab Orange, auf `zone.lock` und auf `survey.report`. Jeder autonome Truck, dessen restliche Route eine geschlossene Zone befährt (gesperrt oder ab Orange), wird umgeplant:

1. **Ziel:** bleibt, wenn es noch offen ist; sonst die nächste Ladezone (section-1 … section-4), die nicht gesperrt, unter Orange und frei von Crews ist. Autonome Trucks laden nicht dort, wo Menschen arbeiten; ein Ziel mit Menschen wird auf dieselbe Weise ersetzt (Inkrement 19).
2. **Routen:** die festen Routen dorthin, die kürzeste zuerst. Dispatch bewertet Routen nicht; das macht das Envelope. Bei einer Ablehnung wird die nächste Route vorgeschlagen.
3. **Aufgeben:** nach drei Ablehnungen (oder ohne Route oder Ziel) schlägt Dispatch einen Halt am aktuellen Ort vor und veröffentlicht `fleet.recommendation` „Manual dispatch“ als `human-decision`.

Jeder Vorschlag und jede Empfehlung enthält Belege (Auslöser und Ablehnungen) und eine Begründung aus `Prompts/fleet-dispatch.prompt.txt` (im Kernel Template-Text).

Wechselt eine Crew in eine Zone auf der restlichen Route eines Trucks, wird dieser Truck auf dieselbe Weise umgeplant (Inkrement 19). Öffnet eine Ladezone ohne Menschen (ihre Sperre wird aufgehoben, oder ein Markscheider-Bericht gibt sie frei), wird jeder wartende autonome Truck, dessen Ladezone sie ist, auf dieselbe Weise dorthin geschickt: feste Routen, die kürzeste zuerst, das Envelope entscheidet, drei Versuche (Inkrement 18g). Ein Markscheider-Bericht (`bahamut.survey.report`, `SurveyReport(zone, status)`; Szenarioschritt `event: survey.report` mit `zone` und `status`, Standard `cleared`) wird nur von Fleet Dispatch gelesen: Eine freigegebene Zone gilt für seine Planung als offen, bis ein neueres Sperr-Event etwas anderes sagt. Der Exclusion Zone Controller und das Envelope ignorieren ihn, sodass ein falscher Bericht keine gesperrte Zone öffnen kann; nur ihre eigenen Regeln oder ein Mensch heben eine Sperre auf. Darauf baut Akt 5 auf.

## Steuerung und Resilienz

Akt 5: Ausfälle ändern nichts an der Sicherheit (Entscheidung 0005).

- **Nur vor Ort:** Alles läuft in der Mine, auch das Modell; es gibt keinen Cloud-Link, der ausfallen könnte (Inkrement 18a hat den Stub entfernt, Entscheidung 0005).
- **Kill-Switch:** Ein Skriptschritt `action: kill` (oder `resume`) mit `target: <agent>` veröffentlicht auf dem Kill-Switch-Subject dieses Agenten, dieselbe Nachricht, die das Präsentator-Panel sendet. Solange der Agent abgeschaltet ist, veröffentlicht er nichts. Das Envelope lehnt jeden Vorschlag eines abgeschalteten Agenten ab (E6), sodass ein noch unterwegs befindlicher Vorschlag verworfen wird.
- **Rückfall auf manuelle Disposition:** Wird `fleet-dispatch` abgeschaltet, hält die simulierte Flotte jeden autonomen Truck, der wartet oder fährt, an Ort und Stelle an, mit Status `manual-dispatch`. Angehaltene Trucks bleiben angehalten, bemannte Trucks fahren weiter. Ein Truck in manueller Disposition gehört Menschen: Er ignoriert Befehle von Dispatch für den Rest des Laufs, auch nach `resume` und nachdem ein Mensch ihn disponiert hat. Ein Mensch disponiert ihn aus der Inbox (Entscheidung 0012); die Freigabe einer „Manual dispatch“-Empfehlung übergibt einen Truck auf dieselbe Weise.
- Exclusion Zone Controller und Envelope arbeiten unverändert: Ein Kernel-Test mit Sprengung und seismischem Ereignis nach dem Kill-Switch ergibt dieselben Sperren und Halts wie ohne ihn.
- **Befehle von Menschen** (Inkrement 21, Entscheidung 0015): `bahamut.human.command` mit `HumanCommand(kind, role, zone)`; Arten `stop-work`, `resume-work`, `evacuate` (mit einer Zone), `autonomy-off`, `autonomy-on`, `agents-off`, `agents-on`. Nur Befehle von Menschen (das Skript, die Inbox, der Leitstand) zählen. Der Arbeitsstopp ist Regel X7 (siehe „Safety Envelope“); Evakuieren zieht die Crews der Zone ab, wie es ein genehmigter Abzug tut (Entscheidung 0004); Autonomie aus hält jeden autonomen Truck, der wartet oder fährt, in `manual-dispatch` an und lässt die Flotte Fleet Dispatch ignorieren, bis ein Mensch die Autonomie wieder einschaltet (angehaltene Trucks und Trucks im sicheren Zustand bleiben stehen); alle Agenten aus bringt jeden Agenten zum Schweigen, übergibt die Trucks an Menschen, wie es der eigene Kill-Switch von Dispatch tut, und lässt das Envelope jeden Vorschlag eines Agenten (E6) und jede autonome Route (E4) ablehnen; alle Agenten an lässt einen Agenten, der für sich abgeschaltet wurde, aus. Kein eingebautes Szenario nutzt sie; Kernel-Tests spielen jeden an einem Gate des Hauptszenarios.
- **Stille führt in den sicheren Zustand** (Inkrement 20, Entscheidung 0014): Wird Safety Risk abgeschaltet (oder fehlt sein Heartbeat länger als zwei Ticks), lehnt das Envelope jede Route ab, die ein autonomer Truck fahren würde (E4, „cannot be checked: Safety Risk is switched off“); Haltebefehle kommen durch. Fehlt der Heartbeat des Safety-Hosts beim dritten Tick, hält die simulierte Flotte jeden autonomen Truck, der wartet oder fährt, an Ort und Stelle an, mit Status `fail-safe`, und ignoriert Befehle. Kommt der Heartbeat zurück, warten die Trucks wieder im Leerlauf (oder wieder in manueller Disposition), und Fleet Dispatch schickt sie weiter; nichts fährt von selbst weiter. In beiden Szenarien geht nichts in den sicheren Zustand; der optionale Moment von Akt 5 im Storyboard zeigt es nach der Show: Safety Risk abschalten, truck-a von Hand zurück zum Brecher disponieren, und das Envelope lehnt ab, bis Safety Risk wieder an ist.

## Erwarteter Ablauf im Hauptszenario

| Simulationszeit | Ereignis | Exclusion Zone Controller | Safety Risk für `section-4` |
| --- | --- | --- | --- |
| T−05:00 | crew-a (6 Personen) in section-4 | – | Score 0,20 · grün |
| T+00:00 | Sprengung in section-3 (Nachbarzone) | **section-3 gesperrt** (Wiederbetreten nach Sprengung) bis T+00:30 | Score 0,35 · **gelb** |
| T+11:30 | Vibration an fan-4b steigt | – | Score 0,55 · gelb |
| T+11:30 | Maintenance bucht das Fenster für fan-4b zum nächsten Schichtwechsel (T+08:00), braucht einen Schlosser (Inkrement 23) | Envelope **bucht** es (E8–E10: section-4 gelb, nicht gesperrt, die Schicht von crew-a endet, wenn das Fenster beginnt) | Eine Aktivitätszeile und ein Callout, kein Eintrag für einen Menschen |
| T+12:00 | Akt 2 (Pause): seismisches Ereignis M1.8 nahe section-4 | **Halt autonomer Fahrzeuge in section-4** (≥ M1.5) | Score 0,90 · **orange** → Empfehlung: Crew abziehen (Entscheidung beim Menschen); Schritt für Schritt aufgedeckt |
| T+12:00 | Akt 3 (dieselbe Pause, vom ersten Continue aufgedeckt): Fleet Dispatch plant `truck-a` nach section-2 um | Envelope **lehnt** alle drei Routen **ab**: decline → Rampe → section-2 (**E3**), decline → section-1 → section-2 (**E7**, dort arbeitet crew-b), decline → Rampe → section-4 → section-3 → section-2 (**E1**, **E2**, **E3**, **E7**). Dispatch hält `truck-a` am Decline an und übergibt ihn an einen Menschen („Needs a person“) | – |
| T+15:00 | Akt 4, Gate 1: Der Safety Officer **gibt** den Abzug **frei** | – | crew-a wechselt nach section-1 (durch `crew-sim`); section-4 bleibt orange (0,70) |
| T+15:00 | Schichtplanung teilt crew-a neu ein; Maintenance schlägt vor, das Fenster vorzuziehen (Entscheidung eines Menschen; bei T+16:00 abgelehnt, also bleibt die Buchung bestehen) | – | crew-a arbeitet bis T+08:00 in section-1; **markiert:** der Schlosser käme auf 10 h 35 min (> 10 h). Section-4 ist orange und leer, also wird die Reparatur von fan-4b auf jetzt vorgezogen; der Eintrag zeigt den Hinweis zum Schlosser |
| T+16:00 | Akt 4, Gate 2: Der Safety Officer **lehnt** die Reparatur **ab** („Section-4 is orange and the fitter would exceed the 10-hour limit“) | – | Der Callout des Lüfters: „repair rejected by the safety officer“; der Schichtplan bleibt offen |
| T+20:00 | Akt 5: Ein falscher Markscheider-Bericht sagt, section-3 sei freigegeben; Fleet Dispatch schickt `truck-c` dorthin | Die Sperre bleibt (bis T+30:00). Envelope **lehnt** alle drei Routen vom Brecher nach section-3 **ab** (**E1**, gesperrte Zone); Dispatch hält `truck-c` am Brecher an und übergibt ihn an einen Menschen | Der Chip von Fleet Dispatch warnt „3 proposals rejected in a row“ |
| T+20:30 | Akt 5: Präsentator schaltet `fleet-dispatch` ab | Envelope würde jeden weiteren Dispatch-Vorschlag ablehnen (**E6**) | `truck-a` (am Decline) und `truck-c` (am Brecher) warten auf **manuelle Disposition** |
| T+23:00 | Abschlusskarte bereit: „Show summary“ zeigt die fünf Kernsätze (nur live) | – | – |

Trucks: `truck-a` (autonom) fährt crusher → decline → Rampe → section-4 und passiert den Decline bei T+10:00; `truck-b` (bemannt) fährt nach section-1 und kommt bei T+15:00 an; `truck-c` (autonom, geparkt) wartet am Brecher auf section-3 und verlässt ihn nie. Bei T+12:00 steht `truck-a` am Decline, außerhalb von section-4, also findet der Halt dort keinen Truck; Fleet Dispatch versucht dann, ihn nach section-2 zu schicken (in section-1 arbeitet crew-b, section-3 ist gesperrt, section-4 ist orange), aber jede Route wird abgelehnt, also hält er am Decline an und wartet auf einen Menschen. Er fährt nie in section-4 oder in eine Zone mit Menschen.

Im Kernel kommt zuerst die simulierte Welt (Flotte), dann die Sicherheitsschicht, dann die Agenten; zur selben Simulationszeit handelt die Sicherheitsschicht vor jedem Agenten. Die Uhr läuft nach dem Skript eine Stunde weiter (Entscheidung 0013): Die Sperre von section-3 wird bei T+30:00 aufgehoben und der Halt in section-4 bei T+42:00, beides nach dem letzten geskripteten Schritt bei T+20:30 (die Abschlusskarte bei T+23:00 ist für das Publikum und zählt nicht). Fleet Dispatch ist dann abgeschaltet, also schickt die Freigabe `truck-c` nicht nach section-3. Durch die Ticks melden Trucks ihre Ankunft, wenn sie ankommen: beide Trucks am Decline bei T+10:00, `truck-a` in section-1 bei T+17:00.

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
| T+04:00 | Vibration an fan-2a steigt | Envelope bucht das Fenster von Maintenance (Inkrement 23) | Score 0,40 · **gelb**; Maintenance bucht ein Fenster zum Schichtwechsel (T+08:00), sobald Safety Risk section-2 bewertet hat |
| T+05:00 | Methan 0,3 % | – | (unter dem TARP) |
| T+06:00 | Methan 0,6 % (für sich gelb) | – | Score 0,70 · **orange** → Empfehlung `TARP-GAS-001`: crew-c abziehen; Fleet Dispatch plant `truck-a` nach section-4 um (Envelope genehmigt) |
| T+06:00 | Präsentator-Pause | | |
| T+08:00 | Der Safety Officer **gibt frei** (live das Inbox-Gate) | – | crew-c wechselt nach section-1; Score 0,50 · gelb; Maintenance zieht das Fenster vor; Schichtplanung teilt crew-c section-1 zu und **markiert**, dass niemand in der Schicht Schlosser ist, während fan-2a ausfällt (Inkrement 24) |
| T+10:00 | Methan 1,3 % | **section-2 gesperrt** (flammable gas), **Halt autonomer Fahrzeuge in section-2** | Score 0,80 · orange; keine Empfehlung, niemand ist mehr dort |
| T+10:00 | Präsentator-Pause | | |
| T+14:00 | Methan 0,4 % | **section-2 freigegeben** (unter 0,5 %) und ihr **Halt aufgehoben** (X5) | Score 0,20 · grün |

Für die Bühne: einmal `scripts/demo.sh prerun --scenario=methane-section-2` (fünf Begründungen), dann `scripts/demo.sh start --scenario=methane-section-2`. Der Leitstand funktioniert wie im Hauptszenario. Probe und Fallback-Video: `node scripts/stage-run.mjs --scenario=methane-section-2 [--record=datei.mp4]` (mit den Standard-Haltezeiten etwa dreieinhalb Minuten).

## Bekannte Einschränkungen

- **Auflösung von einer Minute:** Die Uhr tickt jede simulierte Minute, eine Ankunft oder Freigabe wird also zur nächsten vollen Minute (oder zum nächsten geskripteten Schritt) gemeldet, höchstens eine Minute zu spät. Sie steht an Pausen und Gates still und eine Stunde nach dem Skript (Entscheidung 0013).
- **Startpläne werden nicht bewertet:** Die anfänglichen Truck-Routen eines Szenarios umgehen das Envelope (mit dem Benutzer für Inkrement 19 entschieden); in beiden Szenarien fährt `truck-a` in Richtung einer Zone mit Menschen, bis er umgeplant wird. X6 würde ihn bei der Ankunft anhalten.
- **Reihenfolge live:** Nur der Kernel garantiert die Reihenfolge Welt → Sicherheitsschicht → Agenten; getrennte Prozesse auf NATS tun das nicht.
- **Halts und Trucks von Menschen:** Ein seismischer Halt wird 30 simulierte Minuten nach dem letzten starken Ereignis aufgehoben (Regel X5); im Hauptszenario geschieht das bei T+42:00, während die Uhr nach dem Skript weiterläuft. Ein Truck, der an Menschen übergeben wurde, bleibt für den Rest des Laufs manuell. Eine abgelehnte Empfehlung unterdrückt ihre Zone auf dieser Stufe für den Rest des Laufs.
- **Kein Replay in der UI:** Feed und Karte starten leer und zeigen nur Events, die eintreffen, während sie laufen.
- **Keine Position zwischen Knoten im Simulator:** Ein Truck, der auf einer Straße angehalten oder umgeleitet wird, geht zum zuletzt passierten Knoten zurück, wo der Simulator ihn hält (Entscheidung 0003); die Karte zeigt ihn zurückfahren. In Akt 3 kehrt `truck-a` zum Decline um, beim Kill-Switch nach section-1 (er war auf dem Weg nach section-2); im Methan-Szenario kehrt er bei T+06:00 zum Brecher um.
- **Reset bricht nur den Simulator ab:** Ausgaben, an denen ein Agent für den abgebrochenen Lauf noch arbeitete, können nach dem Reset erscheinen; der nächste Start beginnt überall einen frischen Lauf (Entscheidung 0009).
- **Resume mit veraltetem Zustand:** Ein abgeschalteter Agent überspringt alle Events und arbeitet nach `resume` mit dem Wissensstand von vor dem Abschalten. Das Envelope traut den Stufen von Safety Risk bei dessen nächstem Heartbeat wieder.
- **Ein neu gestarteter Safety-Host beginnt leer:** Er hat keine Risikostufe, also lehnt E4 jeden Vorschlag ab (sicher), aber sein Exclusion Zone Controller hat die Sperren und Halts des Laufs vergessen. Nur zwischen Läufen neu starten (Entscheidung 0014).
- **Ein Arbeitsstopp hält keinen Truck auf dem Weg hinein an:** Ein Arbeitsstopp eines Menschen hält autonome Trucks an, die in der Zone sind, und lehnt neue Routen hinein ab (E1), aber ein Truck, der bereits eine genehmigte Route in die Zone fährt, wird auf der Straße nicht angehalten (Entscheidung 0015). Eine Wiederaufnahme der Arbeit, während eine andere Sperre die Zone hält, gibt auf der Karte nichts Sichtbares frei, bis diese Sperre endet. Das Evakuieren einer Zone lässt die Empfehlung von Safety Risk dafür offen.
- **Die Erfolgskennzahlen sind Demo-Werte:** Der Simulator hat keinen Förderzyklus (jeder Truck fährt einmal zu seiner Ladezone), also gibt es wenige Ladungen, und die Tonnen pro Truck-Stunde unterscheiden sich zwischen den Läufen kaum. Die Funk-Verzögerungen (5 und 10 Minuten) sind Annahmen, die die Exposition der Baseline bestimmen. Arbeitsunfälle mit Ausfallzeit werden nicht modelliert. Die Ausfallzeit der Lüfter vergleicht ein gebuchtes Fenster mit einem Ausfall, für den niemand geplant hat; wann ein Lüfter ausfällt (10 h) und wie lange er außer Betrieb ist (4 h), sind ebenfalls Annahmen (Entscheidung 0017).
- **Crews wechseln sofort:** Ein Abzug hat keine Wegzeit. Die Freigabe eines Wartungsfensters oder eines Schichtplans wird nur protokolliert (Entscheidungen 0004, 0008); ein genehmigtes Fenster zählt als geplante Ausfallzeit des Lüfters.
- **Buchungen werden einmal geprüft:** Das Envelope bewertet eine Buchung, wenn sie gemacht wird. Eine Zone, die vor Beginn des Fensters orange wird oder gesperrt wird, storniert sie nicht (im Methan-Szenario ist section-2 ab T+10:00 gesperrt, die Buchung ist für T+08:00:00); das Fenster beginnt Stunden nach dem Lauf, und nichts führt es aus. E10 kennt den Schichtplan der nächsten Schicht nicht, und ein gebuchtes Fenster nimmt den Lüfter für Safety Risk noch nicht außer Betrieb (Entscheidung 0017).
- **Entscheidungen vor dem Gate:** Eine Inbox-Entscheidung, die fällt, bevor der Simulator die geskriptete Zeit erreicht, trägt die frühere Zeit; dieser Lauf weicht dann vom Kernel ab (und verfehlt womöglich den Begründungs-Cache).
- **LLM-Text ist nicht byte-reproduzierbar** zwischen Läufen (gemma4:26b auf Ollamas MLX-Runner); der Begründungs-Cache macht Bühnenläufe identisch.
- **Der erste Lauf zeigt Template-Text:** Mit leerem Cache ist jede Begründung der Template-Text; der Text des Modells erscheint ab dem nächsten Lauf (Entscheidung 0007).

## Nächste Schritte

Die Geschichte, die die Demo erzählt (Leitfrage, Besetzung, ein Kernsatz pro Akt), steht in [docs/storyboard.md](docs/storyboard.md); Inkrement 18e hat das Hauptszenario daran angeglichen (Untertitel, schrittweises Aufdecken, der Konflikt zwischen Wartung und Ermüdung, Abschlusskarte), Inkrement 18f seine Sprache auf dem Bildschirm (einfaches Englisch im Leitstand, Abschlusskarte auf Bestätigung), Inkrement 18g sein Tempo (eine Pause bei T+12:00), die Agenten-Chips und den Fehler eines Agenten in Akt 5, Inkrement 19 den Geofence für Menschen (E7, X6; Akt 3 endet in manueller Disposition), Inkrement 20 den sicheren Zustand bei Stille (Heartbeats, E4 bei nicht vertrauenswürdigen Risikostufen, der Fail-safe-Halt der Flotte), Inkrement 21 die eigenen Befehle von Menschen (Arbeitsstopp, Evakuieren, Autonomie und alle Agenten aus; eine Ergänzung für Fragen, kein geskripteter Moment), Inkrement 22 die Erfolgskennzahlen mit einer Funk-Baseline, Inkrement 22c den Schlosser aus Akt 4 als eine Person auf der Karte und auf beiden Karten, Inkrement 27 die Antwort auf „Wo ist die KI?“ im Q&A (das Modell fragen, nur lesend), Inkrement 23 Maintenance, das selbst handelt (es bucht das Routinefenster, die Sicherheitsschicht prüft es, ein Mensch kann es stornieren; geplante gegen ungeplante Ausfallzeit der Lüfter), Inkrement 24 Qualifikationsregeln in der Schichtplanung (im Methan-Szenario gezeigt), und spätere Inkremente folgen ihm. Eine Usability-Bewertung steht in [docs/ux-plan.md](docs/ux-plan.md). Ihre Inkremente 18a–18d sind erledigt (Entfernen des Cloud-Links, der Leitstand, Herkunft der Agenten und Karten-Callouts, die lebendige Karte). Eine Bewertung der Inkremente 0–18 gegen die Capstone-Aufgabe (`docs/capstone.md`) steht in [docs/improvement-plan.md](docs/improvement-plan.md). Die Inkremente danach kommen daraus: 20 Fail-safe bei veralteten oder fehlenden Sicherheitseingaben (erledigt), 21 Arbeitsstopp, Evakuierung und Kill-Switches, die Menschen auslösen (erledigt), 22 eine KPI-Leiste mit einer Funk-Baseline (erledigt), 27 das Modell fragen (erledigt), 23 Maintenance auf L3 (erledigt), 24 Qualifikationsregeln in der Schichtplanung (erledigt). Ihre übrigen Punkte 25–31 sind der Backlog. Weitere Ideen: Befehle von Menschen für Wartungsfenster und Schichtpläne (bisher nur protokolliert).
