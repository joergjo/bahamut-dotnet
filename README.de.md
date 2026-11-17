# Bahamut – Agentic Mine Safety Demo

[![CI](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml)

Grundgerüst für die Demo „Agentische KI in der Platinmine“ (Management-Fassung, Akte 2–5).
.NET 10, NATS JetStream als Bus, lokales LLM (gemma4:26b über Ollama) nur für Begründungstexte.

## Leitprinzipien im Code

- **Agenten sind reine Funktionen:** `IAgent<TState>.Decide(state, event) → (state, outputs)`. Keine Systemzeit, kein Zufall, kein I/O.
- **Simulierte Uhr:** Alle Zeiten sind `SimTimeMs` relativ zu T+0. Echte Zeit bestimmt nur das Tempo des Simulators.
- **LLM erklärt, entscheidet nie:** Nach der Entscheidung holt der Host eine Begründung über einen Microsoft-Agent-Framework-Agenten (zustandslos, keine Tools, Temperatur 0, fester Seed, Reasoning aus) und cacht sie unter Modell, Prompt-Version und `InputHash`. Ohne Modell greift ein deterministischer Template-Text.
- **Austauschbarer LLM-Provider:** `ChatClientFactory` in `Bahamut.Llm` ist der einzige Code, der den Provider kennt (heute Ollama); alles andere sieht nur `IChatClient`. Siehe `docs/decisions/0001-agent-framework-for-rationales.md`.
- **Ein Bus, ein Audit-Trail:** Alles läuft unter `bahamut.>` in den JetStream-Stream `BAHAMUT`.
- **Kill-Switch pro Agent:** `bahamut.control.killswitch.<agent>` mit `{"action":"kill"}` bzw. `"resume"`. Der Agent verstummt, das Envelope lehnt seine Vorschläge ab (E6), und ein abgeschalteter Fleet Dispatch schickt autonome Trucks in die manuelle Disposition (siehe „Steuerung und Resilienz“).

## Projekte

| Projekt | Inhalt |
| --- | --- |
| `Bahamut.Contracts` | Events, Subjects, Minenlayout, Bus-Abstraktion, In-Memory-Bus (keine Pakete) |
| `Bahamut.Scenario` | Szenario-Modell und Compiler: Skript → deterministische Event-Folge; Flotten- und Crew-Simulator, Cloud-Link-Stub (keine Pakete) |
| `Bahamut.Agents.Core` | Agenten-Vertrag, Host-Schleife, Replay, Begründungs-Provider mit Cache, versionierte Prompt-Templates, Begründungs-Rubrik (keine Pakete) |
| `Bahamut.Llm` | `ChatClientFactory` (Provider aus der Konfiguration), `AgentFrameworkRationaleProvider` (Microsoft Agent Framework, OllamaSharp), `RationaleEvaluation` (Rubrik als lokale Agent-Framework-Evaluation) |
| `Bahamut.Bus.Nats` | NATS-JetStream-Bus (NATS.Net) |
| `Bahamut.Simulator` | Spielt `scenarios/*.yaml` auf den Bus, mit Präsentator-Pausen, und betreibt die simulierte Welt live (YamlDotNet) |
| `Bahamut.Agents` | Entscheidungslogik und Prompt-Templates der Agenten (keine Pakete): `SafetyRiskAgent` (L2) fusioniert Seismik, Bewetterung, Sprengung und Crew-Daten → TARP-Stufe + Empfehlung; `FleetDispatchAgent` (L3) plant autonome Trucks innerhalb des Safety Envelope um; `MaintenanceAgent` (L3) schlägt Wartungsfenster für Lüfter vor und zieht sie vor; `ShiftPlanningAgent` (L2) teilt abgezogene Crews neu ein und meldet Verstöße gegen die Ermüdungsregel |
| `Bahamut.Agents.SafetyRisk`, `Bahamut.Agents.FleetDispatch`, `Bahamut.Agents.Maintenance`, `Bahamut.Agents.ShiftPlanning` | Hosts der Agenten: NATS, Konfiguration, LLM-Begründungen (gemeinsames Setup in `Bahamut.Llm.AgentHosting`) |
| `Bahamut.Demo.Kernel` | Deterministischer Kernel: Szenario und alle Komponenten in einem Prozess über eine FIFO-Queue, kein Bus, kein LLM (keine Pakete) |
| `Bahamut.Safety.ExclusionZone` | Exclusion Zone Controller (Sicherheitsschicht, kein Agent): Sprengung → Zonensperre, Seismik ≥ M1.5 → Halt der Flotte (keine Pakete) |
| `Bahamut.Safety.Envelope` | Safety Envelope (Sicherheitsschicht, kein Agent): prüft vorgeschlagene Fahrbefehle gegen die Regeln E1–E6, genehmigt oder lehnt ab (keine Pakete) |
| `Bahamut.Safety.Host` | Betreibt die Sicherheitsschicht (Exclusion Zone, Envelope) auf NATS |
| `Bahamut.Presentation` | Was die UI und die Kernel-Tabelle zeigen, ohne Blazor: kurze Event-Texte (`EventText`), das Modell des Agenten-Feeds (`Feed`, Filter, Kategorien, Tönungen, Agentenaktivität) (keine Pakete) |
| `Bahamut.Web` | Blazor-Server-UI (globales Interactive Server): Live-Agenten-Feed vom Bus |
| `Bahamut.Tests` | xUnit: Wildcards, Simulationszeit, Compiler, Agentenlogik, Determinismus, Kill-Switch und Rückfall auf manuelle Disposition, Unabhängigkeit vom Cloud-Link, Modell des Agenten-Feeds und Bus-Listener, Cache, Begründungs-Provider mit Fake-`IChatClient`, Prompt-Versionen, Rubrik und Evaluationsset für Begründungen (Live-Lauf optional), Demo-Kernel und Golden Log |

## Loslegen

```bash
dotnet build
dotnet test

# Ganzes Szenario in einem Prozess, ohne NATS, ohne Modell: gibt jedes Event als Tabelle aus
dotnet run --project src/Bahamut.Demo.Kernel                  # oder: -- --jsonl

docker compose up -d          # NATS mit JetStream auf :4222, Monitoring auf :8222
ollama pull gemma4:26b        # optional; ohne Modell: --no-llm

# Terminal 1: deterministische Sicherheitsschicht
dotnet run --project src/Bahamut.Safety.Host

# Terminals 2 und 3: Agenten
dotnet run --project src/Bahamut.Agents.SafetyRisk            # oder: -- --no-llm
dotnet run --project src/Bahamut.Agents.FleetDispatch         # oder: -- --no-llm
dotnet run --project src/Bahamut.Agents.Maintenance           # oder: -- --no-llm
dotnet run --project src/Bahamut.Agents.ShiftPlanning         # oder: -- --no-llm

# Terminal 4: Web-UI, danach http://localhost:5080 öffnen
dotnet run --project src/Bahamut.Web

# Terminal 5: Szenario (Enter an den Pausen; hier kein --fast, Dispatch braucht die Pause bei T+12)
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
```

Mitlesen auf dem Bus ohne UI (mit der `nats`-CLI): `nats sub "bahamut.>"`. Agenten- und Safety-Hosts behalten ihren Zustand zwischen Szenarioläufen; vor einem erneuten Abspielen neu starten.

### Demo-Kernel und Golden Log

`Bahamut.Demo.Kernel` spielt ein eingebautes Szenario (`BuiltInScenarios`, per Test identisch zu `scenarios/*.yaml` gehalten) mit allen Komponenten in einem Prozess. Jedes Szenario-Event geht in Registrierungsreihenfolge an jede Komponente (erst die Sicherheitsschicht, ab Inkrement 2, dann die Agenten); ihre Ausgaben kommen in eine FIFO-Queue, die vor dem nächsten Szenario-Event abgearbeitet wird. Agenten laufen über dieselbe `AgentComponent` wie der Live-`AgentHost`, mit Template-Begründungen.

Das vollständige Event-Log des Hauptszenarios ist in `tests/golden/seismic-after-blast.jsonl` festgeschrieben (JSON Lines, LF). Der Golden-Log-Test schlägt bei jeder Änderung an Entscheidungen, Ids, Reihenfolge oder Payloads fehl. Nach einer gewollten Änderung (Gewichte, Schwellwerte, Zeitpunkte, neue Komponenten) neu erzeugen, den Diff prüfen und in der Commit-Nachricht erwähnen:

```bash
BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"
```

### Begründungen vorab erzeugen (für die Bühne)

Alle Hosts aus dem Repository-Wurzelverzeichnis ohne `--no-llm` starten, das Modell aufwärmen und das Szenario **mit seinen Pausen** abspielen; die Texte landen in `rationale-cache/` und werden danach ohne Latenz und byte-gleich wiederverwendet:

```bash
curl -s http://localhost:11434/api/generate -d '{"model":"gemma4:26b","prompt":"ok","stream":false,"think":false}' > /dev/null
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
```

An der Pause „Act 2“ (T+12:00) warten, bis Safety Risk `risk.recommendation` und Fleet Dispatch zwei `fleet.cmd.proposed` geloggt haben, erst dann Enter drücken. Ein Agent veröffentlicht alle Ausgaben zu einem Event erst, wenn das Modell deren Begründung geschrieben hat. Ohne das Warten (oder mit `--no-pause`/`--fast`) weicht der Lauf von der Show ab: Dispatch erfährt von Orange erst, nachdem `truck-a` die Rampe passiert hat, und die geskriptete Freigabe bei T+15:00 kann vor der Empfehlung eintreffen, sodass niemand abgezogen wird. Erwartetes Ergebnis: sechs Dateien (`safety-risk_v2` ×1, `fleet-dispatch_v1` ×2, `maintenance_v1` ×2, `shift-planning_v1` ×1). Jede Änderung am Szenario oder an einer Prompt-Version macht gecachte Texte ungültig.

Konfiguration über Umgebungsvariablen: `NATS_URL`, `BAHAMUT_RATIONALE_CACHE`.

Die LLM-Einstellungen stehen im Abschnitt `Llm` von `src/Bahamut.Agents.SafetyRisk/appsettings.json` und lassen sich per Umgebungsvariable überschreiben:

| Einstellung | Umgebungsvariable | Standard |
| --- | --- | --- |
| Provider | `Llm__Provider` | `ollama` (bisher der einzige Provider) |
| Modell (auch das Modell-Tag im Cache) | `Llm__Model` | `gemma4:26b` |
| Endpoint | `Llm__Endpoint` | `http://localhost:11434/` |
| Seed | `Llm__Seed` | `42` |
| Request-Timeout | `Llm__TimeoutSeconds` | `120` |

Ist das Modell nicht erreichbar, läuft in einen Timeout oder liefert eine leere oder abgeschnittene Antwort, nutzt der Agent den Template-Text und cacht nichts.

### Begründungs-Prompts und Qualität

- **Versionierte Prompts:** Der Begründungs-Prompt jedes Agenten liegt in einer Template-Datei, z. B. `src/Bahamut.Agents/Prompts/safety-risk.prompt.txt` (in die Assembly eingebettet). Der Kopf enthält `name` und `version`; bei jeder Textänderung die Version erhöhen. Ein Test pinnt den Hash jedes veröffentlichten Prompt-Texts, sodass eine Änderung ohne Versionssprung in der CI fehlschlägt.
- **Cache-Schlüssel:** `rationale-cache/{model}-{promptVersion}-{inputHash}.json`. Eine neue Prompt-Version liefert nie Text, der für einen älteren Prompt geschrieben wurde; nach einem Versionssprung den Cache mit `--fast` neu erzeugen.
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
- **Läufe:** Ein neuer Szenariolauf (sein erstes Event, `sim-0001`) leert den Feed. Der Feed zeigt nur Events, die seit dem Start der UI eingetroffen sind; die UI also vor dem Szenario starten. Die Kopfzeile zeigt, ob der Bus verbunden ist; die UI verbindet sich selbst neu.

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

Szenarien deklarieren Trucks unter `trucks:` (`id`, `type`: `autonomous` oder `manned`, Startknoten `start`, Ladezone `loadingPoint`). Jeder startet zu Szenariobeginn auf der kürzesten Route zu seiner Ladezone. Der `FleetSimulator` fährt die Trucks mit 200 m/min, aktualisiert die Positionen bei jedem eintreffenden Event und veröffentlicht `fleet.state` bei jeder Änderung. Er führt nur `fleet.cmd.approved` aus (wenn die Route dort beginnt, wo der Truck steht, den Straßen folgt und der Truck nicht angehalten ist) sowie `fleet.halt` (hält autonome Trucks in der Zone an). Vorschläge werden nie ausgeführt.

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

Nur die simulierte Welt handelt danach: `CrewSimulator` zieht jede Crew in der Zone der Empfehlung zur Sammelzone ab (section-1, am Decline), sonst zur nächsten offenen Zone, jeweils nur, wenn sie erreichbar ist, ohne eine gesperrte oder orange Zone zu betreten. Ohne Freigabe bewegt sich nichts. Nach einer Ablehnung empfiehlt Safety Risk für diese Zone auf dieser Stufe nicht erneut, nur bei einer Eskalation (Entscheidung 0004). Live wird die Inbox (Inkrement 12) diese Entscheidungen veröffentlichen; bis dahin spielt der Simulator die geskriptete ab.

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
- **Kill-Switch:** Ein Skriptschritt `action: kill` (oder `resume`) mit `target: <agent>` veröffentlicht auf dem Kill-Switch-Subject dieses Agenten, dieselbe Nachricht, die das Regie-Panel senden wird. Solange der Agent abgeschaltet ist, veröffentlicht er nichts. Das Envelope lehnt jeden Vorschlag eines abgeschalteten Agenten ab (E6), sodass ein noch unterwegs befindlicher Vorschlag verworfen wird.
- **Rückfall auf manuelle Disposition:** Wird `fleet-dispatch` abgeschaltet, hält die simulierte Flotte jeden autonomen Truck, der wartet oder fährt, an Ort und Stelle an, mit Status `manual-dispatch`. Angehaltene Trucks bleiben angehalten, bemannte Trucks fahren weiter. Ein Truck in manueller Disposition ignoriert Befehle von Dispatch, auch nach `resume`; nur ein genehmigter Befehl von jemand anderem setzt ihn wieder in Bewegung.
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

Im Kernel kommt zuerst die simulierte Welt (Flotte), dann die Sicherheitsschicht, dann die Agenten; zur selben Simulationszeit handelt die Sicherheitsschicht vor jedem Agenten. Die Sperre von section-3 wird mit dem ersten Welt-Event ab T+00:30 aufgehoben, das das Hauptszenario nicht erreicht.

Gewichte und Schwellwerte sind Demo-Werte (`SafetyRiskAgent.Assess`, `ExclusionZoneRules`), keine echten TARP- oder Minenstandard-Werte.

## Bekannte Einschränkungen

- **Keine Uhr-Ticks:** Die Zeit schreitet nur mit Events voran. Aufgehobene Sperren und Truck-Positionen werden beim nächsten Event veröffentlicht, nicht im exakten Moment, und der Simulator stoppt die Flotte, wenn das Skript endet (Entscheidung 0002).
- **Reihenfolge live:** Nur der Kernel garantiert die Reihenfolge Welt → Sicherheitsschicht → Agenten; getrennte Prozesse auf NATS tun das nicht.
- **Veraltete Ladezone:** Nach einer Umplanung nennt `FleetState.LoadingPoint` noch die ursprüngliche Ladezone (Entscheidung 0003).
- **Halts und manuelle Disposition sind dauerhaft** innerhalb eines Laufs: Nichts hebt ein `fleet.halt` auf, und es gibt noch keinen Dispositionsbefehl eines Menschen, der einen Truck aus der manuellen Disposition zurückholt (Status `manual-dispatch` nach dem Kill-Switch oder eine „Manual dispatch“-Empfehlung). Eine abgelehnte Empfehlung unterdrückt ihre Zone auf dieser Stufe außerdem für den Rest des Laufs.
- **Kein Replay in der UI:** Der Feed startet leer und zeigt nur Events, die eintreffen, während er läuft.
- **Hosts behalten Zustand zwischen Läufen:** Wird das Szenario erneut abgespielt, ohne die Agenten- und Safety-Hosts neu zu starten, ergibt sich ein anderer Lauf (z. B. keine neue Empfehlung); ein Reset kommt mit der Simulatorsteuerung (Inkrement 13).
- **Resume mit veraltetem Zustand:** Ein abgeschalteter Agent überspringt alle Events und arbeitet nach `resume` mit dem Wissensstand von vor dem Abschalten.
- **Crews wechseln sofort:** Ein Abzug hat keine Wegzeit. Die Freigabe einer Flottenempfehlung oder eines Wartungsfensters bewirkt noch nichts (Entscheidung 0004).
- **LLM-Text ist nicht byte-reproduzierbar** zwischen Läufen (gemma4:26b auf Ollamas MLX-Runner); der Begründungs-Cache macht Bühnenläufe identisch.
- **Live mit Modell zählt das Tempo:** Ein Agent veröffentlicht die Ausgaben zu einem Event erst, wenn deren Begründung geschrieben ist; der geskriptete Lauf entspricht dem Kernel daher nur, wenn der Präsentator bei T+12:00 wartet oder der Cache voll ist (siehe Begründungen vorab erzeugen).

## Nächste Schritte

1. Blazor-Server-UI: Minenkarte, Safety-Officer-Inbox, Regie-Panel
2. Bühnenbetrieb (ein Startbefehl, Vorablauf für den Begründungs-Cache)
3. Methan-Szenario für Rückfragen
