# Implementierungsplan Bahamut

Stand: 17.11.2026 · Ziel: Management-Fassung der Demo (Akte 2–5, Englisch, ca. 10 min)

Der Plan zerlegt die Demo in kleine Inkremente. Jedes Inkrement baut, hat eigene Tests und endet mit etwas Vorführbarem. Die Reihenfolge stellt sicher, dass Akt 3 (Agenten stimmen sich ab, der Envelope lehnt ab) früh funktioniert und die UI zuletzt kommt.

## Arbeitsweise pro Inkrement

1. Nächstes offenes Inkrement in der Statusliste wählen; Abhängigkeiten prüfen.
2. Logik zuerst in paketfreien Projekten (`Contracts`, `Scenario`, `Agents.Core`, Agenten-Logik). Nur Hosts, Bus und UI hängen an Paketen.
3. Tests schreiben: Einheitstests für die Logik, dazu den Golden-Log-Test aus Inkrement 1 erweitern.
4. Verifizieren:
    - Mit NuGet-Zugang: `dotnet build && dotnet test`.
    - Ohne NuGet (Claude-Cloud-Umgebung): paketfreie Projekte bauen und die Testdateien über den Offline-Prüfstand laufen lassen (siehe `CLAUDE.md`). CI auf GitHub prüft den Rest.
5. Status unten abhaken, `README.md` und `README.en.md` anpassen, Szenario-Tabelle aktualisieren.
6. Keine Änderung an Gewichten, Schwellwerten oder Szenario-Zeiten ohne Anpassung des Golden-Logs und einen Satz im Commit.

### Leitplanken für jedes Inkrement

- Entscheidungen nur deterministisch: Regeln, feste Routen, simulierte Zeit. Das LLM schreibt nur `Rationale`-Texte.
- Die Sicherheitsschicht (Exclusion Zone Controller, Safety Envelope) ist kein Agent, nutzt kein LLM und kann nur einschränken.
- Evakuierung und Stop-Work bleiben `DecisionType.HumanDecision`; kein Code löst sie automatisch aus.
- Neue Subjects nur in `Subjects.cs`, neue Payloads nur in `Payloads.cs`.
- Alle Bezeichner, Ausgaben und UI-Texte auf Englisch; Doku auf Deutsch und Englisch.

## Übersicht

| Nr. | Inkrement | Ergebnis | Hängt ab von | Akt |
| --- | --- | --- | --- | --- |
| 0 | Baseline und CI | Build und Tests laufen auf dem Mac und in GitHub Actions | – | – |
| 1 | Deterministischer Demo-Kernel | Alle Komponenten in einem Prozess, Golden-Log-Test | 0 | alle |
| 2 | Exclusion Zone Controller | Sprengung sperrt section-3, Fahrzeuge halten | 1 | 1, 2 |
| 3 | Flotte und Routen im Simulator | Lkw mit festen Routen, `fleet.state`-Events | 1 | 3 |
| 4 | Safety Envelope | Prüft Vorschläge, lehnt ab, gibt frei | 2, 3 | 3 |
| 5 | Fleet Dispatch Agent | Plant um, erste Route wird abgelehnt, zweite freigegeben | 4 | 3 |
| 6 | Maintenance Trigger Agent | Zieht Wartung von fan-4b vor | 1 | 3 |
| 7 | Human-Decision-Fluss | Freigabe der Empfehlung bewegt crew-a (statt Skriptzeile) | 1 | 4 |
| 8 | Shift Planning Agent | Verteilt crew-a um, meldet Ermüdungsverstoß | 7 | 3, 4 |
| 9 | Steuerung und Robustheit | Cloud-Trennung, Kill-Switch Dispatch, Rückfall auf manuell | 5 | 5 |
| 10 | Blazor-Grundgerüst und Agenten-Feed | Live-Feed aller Bus-Events im Browser | 1 | alle |
| 11 | Minenkarte | SVG-Plan mit Zonenfarben, Fahrzeugen, Crews | 10, 3 | alle |
| 12 | Safety-Officer-Inbox | Empfehlungen freigeben oder ablehnen | 10, 7 | 4 |
| 13 | Regie-Panel | Szenario starten, Pausen, Kill-Switch, Cloud trennen | 10, 9 | alle |
| 14 | Bühnenbetrieb | Ein Startbefehl, Begründungs-Cache, Fallback-Video-Checkliste | 13 | – |
| 15 | Methan-Szenario | Zweites Skript für Rückfragen | 4 | Reserve |

## Inkremente im Detail

### 0 · Baseline und CI

- **Ziel:** Das vorhandene Gerüst baut überall; Claude kann Ergebnisse ohne NuGet-Zugang prüfen.
- **Umfang:** Git-Repository auf GitHub, Workflow `.github/workflows/ci.yml` (`dotnet build`, `dotnet test` mit .NET 10), Fehler aus dem ersten Build auf dem Mac beheben.
- **Akzeptanz:** CI grün; `dotnet run` von Simulator und Safety Risk gegen lokales NATS liefert die Empfehlung für section-4.
- **Hinweis:** Mit dem Repo auf GitHub kann Claude es in späteren Sitzungen direkt einbinden und CI-Ergebnisse lesen.

### 1 · Deterministischer Demo-Kernel

- **Ziel:** Ein Prozess, der Szenario und alle Komponenten synchron über eine FIFO-Warteschlange verarbeitet. Das ist die Grundlage für alle späteren Tests, unabhängig von NATS.
- **Umfang:** `Bahamut.Demo.Kernel` (paketfrei): registriert Komponenten (`IAgent<T>` und Sicherheitsschicht), verarbeitet Events strikt der Reihe nach, schreibt den Log. Begründungen über `TemplateRationaleProvider`.
- **Akzeptanz:** Golden-Log-Test: Der vollständige Event-Log des Hauptszenarios wird als JSON-Lines-Datei unter `tests/golden/` verglichen; zwei Läufe sind byte-gleich.
- **Demo-Nachweis:** `dotnet run --project src/Bahamut.Demo.Kernel` druckt den kompletten Ablauf als Tabelle.

### 2 · Exclusion Zone Controller

- **Ziel:** Die deterministische Sicherheitsschicht aus Akt 1 und 2, ausdrücklich kein Agent.
- **Umfang:** Komponente `Bahamut.Safety.ExclusionZone`. Regeln:
    - X1: `blast.fired` → `zone.lock` für die Zone (Grund „blast re-entry“), Freigabe erst nach Zeitfenster (Demo: 30 min Simulationszeit).
    - X2: Seismik ab Magnitude 1.5 → `fleet.halt` für autonome Fahrzeuge in der Zone, sofort.
    - X3: Keine Abhängigkeit von Agenten-Events; arbeitet nur auf Sensor- und Sprengungsdaten.
- **Akzeptanz:** Tests für X1–X3; im Golden-Log stehen Sperre und Halt vor jeder Agenten-Ausgabe zum selben Zeitpunkt.

### 3 · Flotte und Routen im Simulator

- **Ziel:** Fahrzeuge, die der Dispatch umplanen kann.
- **Umfang:**
    - `MineLayout` um einen festen Routengraphen erweitern (Knoten: Zonen, `decline`, `crusher`; Kanten fest).
    - Szenario-Abschnitt `trucks:` mit Id, Typ (`autonomous` oder `manned`), Startzone, Ladestelle.
    - Simulator veröffentlicht `fleet.state` je Lkw bei Start und bei jeder Zustandsänderung; er führt nur `fleet.cmd.approved` und `fleet.halt` aus.
- **Akzeptanz:** Compiler-Tests für `trucks:`; Simulator-Logik ignoriert nicht freigegebene Kommandos (Test).

### 4 · Safety Envelope

- **Ziel:** Das zentrale Bauteil aus Akt 3: Agenten schlagen vor, der Envelope entscheidet.
- **Umfang:** Komponente `Bahamut.Safety.Envelope`, liest `zone.lock`, `risk.zone`, `crew.position`, `fleet.state` und prüft `fleet.cmd.proposed`. Regeln:
    - E1: keine Route durch gesperrte Zonen.
    - E2: kein autonomes Fahrzeug in eine Zone mit Risiko ab Orange.
    - E3: keine autonome Route durch Zonen, die an eine Zone ab Orange grenzen (Demo-Regel, trifft `section-5-ramp`).
    - E4: Fail-safe: fehlen aktuelle Zonendaten, wird abgelehnt.
    - E5: Der Envelope erzeugt nie eigene Fahrbefehle, nur `envelope.verdict` (mit verletzter Regel) und bei Freigabe `fleet.cmd.approved`.
- **Akzeptanz:** Je Regel ein Test; Eigenschaftstest über alle Routen des Graphen: Keine Freigabe verletzt E1–E3.

### 5 · Fleet Dispatch Agent (L3)

- **Ziel:** Sichtbare Koordination: Dispatch reagiert auf die Risikobewertung und plant innerhalb des Envelopes um.
- **Umfang:** Agent `fleet-dispatch`. Bei `risk.zone` ab Orange oder `zone.lock` werden betroffene autonome Lkw umgeplant. Routenwahl: kürzeste feste Route zuerst; bei `envelope.verdict` mit Ablehnung nächste Route. Begründungstext für Umplanungen.
- **Akzeptanz:** Golden-Log zeigt in Akt 3: Vorschlag über `section-5-ramp` → Ablehnung (E3) → zweiter Vorschlag → Freigabe. Höchstens drei Versuche, danach Lkw halten und Empfehlung „manual dispatch“.

### 6 · Maintenance Trigger Agent (L3)

- **Ziel:** Ein zweiter Agent, der dieselbe Lage anders nutzt.
- **Umfang:** Agent `maintenance`. Regel: steigende Vibration an einem Lüfter → Wartungsfenster vorschlagen; liegt die Zone ab Orange und ist leer, Fenster sofort vorziehen. Ausgabe `maint.window.proposed` mit Begründung.
- **Akzeptanz:** Tests für normales und vorgezogenes Fenster; Golden-Log enthält den Vorschlag nach dem Abzug von crew-a.

### 7 · Human-Decision-Fluss

- **Ziel:** Akt 4 wird echt: Die Freigabe durch den Safety Officer löst den Abzug aus.
- **Umfang:** Payload `HumanDecision` (Empfehlungs-Id, `approved` oder `rejected`, Rolle, Kommentar). Simulator reagiert auf freigegebene Abzugs-Empfehlungen mit `crew.position`. Im Szenario ersetzt ein Schritt `decision:` die bisherige Skriptzeile, damit Kernel-Läufe deterministisch bleiben; live kommt die Entscheidung aus der Inbox (Inkrement 12).
- **Akzeptanz:** Test: ohne Freigabe kein Abzug; abgelehnte Empfehlung wird geloggt, Safety Risk empfiehlt auf derselben Stufe nicht erneut.

### 8 · Shift Planning Agent (L2)

- **Ziel:** Der Konflikt aus Akt 3: Umplanung trifft auf eine Ermüdungsregel.
- **Umfang:** Szenario-Abschnitt mit Personen je Crew (Id, Qualifikation, bisher gearbeitete Stunden). Agent `shift-planning` schlägt nach dem Abzug eine Neuverteilung vor und markiert Verstöße (Demo-Regel: maximal 10 Stunden je Schicht). Nur Empfehlung.
- **Akzeptanz:** Tests für Verteilung und genau einen markierten Verstoß im Hauptszenario.

### 9 · Steuerung und Robustheit

- **Ziel:** Akt 5: Ausfälle ändern nichts an der Sicherheit.
- **Umfang:**
    - `cloud.disconnect` und `cloud.reconnect`: Stub-Komponente „cloud sync“, die nur ihren Status meldet; kein Agent hängt davon ab.
    - Kill-Switch für `fleet-dispatch`: Envelope verwirft offene Vorschläge dieses Agenten; Lkw bleiben stehen, Status „manual dispatch“.
    - Kill-Switch per Szenario-Schritt (`action: kill`, `target: fleet-dispatch`), damit der Kernel ihn deterministisch abspielt.
- **Akzeptanz:** Test: Nach Kill-Switch keine Freigaben mehr für Dispatch-Vorschläge; Exclusion Zone und Envelope arbeiten unverändert.

### 10 · Blazor-Grundgerüst und Agenten-Feed

- **Ziel:** Erste sichtbare Oberfläche.
- **Umfang:** Projekt `Bahamut.Web` (Blazor Server), Hintergrunddienst abonniert `bahamut.>` und verteilt Events an die Seiten. Feed: Zeit, Quelle, Subject, Kurztext, Begründung ausklappbar; Filter für Sensorrauschen; aktiver Agent hervorgehoben.
- **Akzeptanz:** Feed zeigt den kompletten Szenario-Lauf live; Darstellungslogik (Kurztexte, Filter) als paketfreie Klassen mit Tests.

### 11 · Minenkarte

- **Umfang:** Statisches SVG des Routengraphen; Zonen in TARP-Farben, Sperrzonen schraffiert, Lkw (autonom und bemannt unterscheidbar), Crews mit Kopfzahl; abgelehnte Route kurz rot. Bahamut-Logo im Kopf.
- **Akzeptanz:** Zustandsmodell der Karte (paketfrei) mit Tests aus dem Golden-Log; manuelle Sichtprüfung auf 1920×1080.

### 12 · Safety-Officer-Inbox

- **Umfang:** Offene Empfehlungen mit TARP-Stufe, Evidenz (verlinkt in den Feed), Begründung; Buttons Approve, Reject, Ask; publiziert `human.decision`.
- **Akzeptanz:** Eine Entscheidung erscheint genau einmal auf dem Bus; erledigte Empfehlungen verschwinden aus der Inbox.

### 13 · Regie-Panel

- **Umfang:** Simulator per Bus steuerbar (`bahamut.sim.control`: start, continue, speed); Panel mit Szenario-Start, Weiter an Pausen, Cloud trennen, Kill-Switch je Agent, Reset.
- **Akzeptanz:** Kompletter Durchlauf der Akte 2–5 nur über das Panel, ohne Terminal.

### 14 · Bühnenbetrieb

- **Umfang:** Ein Startbefehl für NATS, Agenten, Simulator und UI (Skript oder .NET Aspire); Vorab-Lauf zur Erzeugung des Begründungs-Caches mit gemma4:26b; Checkliste für Proben und Fallback-Video.
- **Akzeptanz:** Kaltstart bis Demo-bereit in unter 2 Minuten auf dem MacBook; Demo läuft vollständig offline.

### 15 · Methan-Szenario

- **Umfang:** `scenarios/methane-section-2.yaml`, Gas-Payload und Regeln in Safety Risk und Exclusion Zone, TARP-Stufen wie im Schema aus der Vorarbeit.
- **Akzeptanz:** Eigener Golden-Log; Hauptszenario unverändert.

## Status

- [ ] 0 Baseline und CI
- [ ] 1 Deterministischer Demo-Kernel
- [ ] 2 Exclusion Zone Controller
- [ ] 3 Flotte und Routen im Simulator
- [ ] 4 Safety Envelope
- [ ] 5 Fleet Dispatch Agent
- [ ] 6 Maintenance Trigger Agent
- [ ] 7 Human-Decision-Fluss
- [ ] 8 Shift Planning Agent
- [ ] 9 Steuerung und Robustheit
- [ ] 10 Blazor-Grundgerüst und Agenten-Feed
- [ ] 11 Minenkarte
- [ ] 12 Safety-Officer-Inbox
- [ ] 13 Regie-Panel
- [ ] 14 Bühnenbetrieb
- [ ] 15 Methan-Szenario

Erledigt vor diesem Plan: Contracts, Szenario-Compiler, Agenten-Kern mit Begründungs-Cache, NATS-Bus, Simulator, Safety Risk Agent, 23 Tests.
