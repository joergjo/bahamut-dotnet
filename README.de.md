# Bahamut – Agentic Mine Safety Demo

Grundgerüst für die Demo „Agentische KI in der Platinmine“ (Management-Fassung, Akte 2–5).
.NET 10, NATS JetStream als Bus, lokales LLM (gemma4:26b über Ollama) nur für Begründungstexte.

## Leitprinzipien im Code

- **Agenten sind reine Funktionen:** `IAgent<TState>.Decide(state, event) → (state, outputs)`. Keine Systemzeit, kein Zufall, kein I/O.
- **Simulierte Uhr:** Alle Zeiten sind `SimTimeMs` relativ zu T+0. Echte Zeit bestimmt nur das Tempo des Simulators.
- **LLM erklärt, entscheidet nie:** Der Host holt nach der Entscheidung eine Begründung (Temperatur 0, fester Seed) und cacht sie unter dem `InputHash`. Ohne Modell greift ein deterministischer Template-Text.
- **Ein Bus, ein Audit-Trail:** Alles läuft unter `bahamut.>` in den JetStream-Stream `BAHAMUT`.
- **Kill-Switch pro Agent:** `bahamut.control.killswitch.<agent>` mit `{"action":"kill"}` bzw. `"resume"`.

## Projekte

| Projekt | Inhalt |
| --- | --- |
| `Bahamut.Contracts` | Events, Subjects, Minenlayout, Bus-Abstraktion, In-Memory-Bus (keine Pakete) |
| `Bahamut.Scenario` | Szenario-Modell und Compiler: Skript → deterministische Event-Folge (keine Pakete) |
| `Bahamut.Agents.Core` | Agenten-Vertrag, Host-Schleife, Replay, Begründungs-Provider mit Cache (keine Pakete) |
| `Bahamut.Bus.Nats` | NATS-JetStream-Bus (NATS.Net) |
| `Bahamut.Simulator` | Spielt `scenarios/*.yaml` auf den Bus, mit Präsentator-Pausen (YamlDotNet) |
| `Bahamut.Agents.SafetyRisk` | Erster Agent (L2): fusioniert Seismik, Bewetterung, Sprengung, Crews → TARP-Stufe + Empfehlung |
| `Bahamut.Tests` | xUnit: Wildcards, Simulationszeit, Compiler, Agentenlogik, Determinismus, Kill-Switch, Cache |

## Loslegen

```bash
dotnet build
dotnet test

docker compose up -d          # NATS mit JetStream auf :4222, Monitoring auf :8222
ollama pull gemma4:26b        # optional; ohne Modell: --no-llm

# Terminal 1: Agent
dotnet run --project src/Bahamut.Agents.SafetyRisk            # oder: -- --no-llm

# Terminal 2: Szenario (Enter an den Pausen)
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
```

Mitlesen auf dem Bus (mit der `nats`-CLI): `nats sub "bahamut.>"`.

### Begründungen vorab erzeugen (für die Bühne)

Einmal mit Modell und `--fast` laufen lassen; die Texte landen in `rationale-cache/` und werden danach ohne Latenz und byte-gleich wiederverwendet:

```bash
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --fast
```

Konfiguration über Umgebungsvariablen: `NATS_URL`, `OLLAMA_URL`, `BAHAMUT_MODEL`, `BAHAMUT_RATIONALE_CACHE`.

## Erwarteter Ablauf im Hauptszenario

| Simulationszeit | Ereignis | Safety Risk für `section-4` |
| --- | --- | --- |
| T−05:00 | crew-a (6 Personen) in section-4 | Score 0,20 · grün |
| T+00:00 | Sprengung in section-3 (Nachbarzone) | Score 0,35 · **gelb** |
| T+11:30 | Vibration an fan-4b steigt | Score 0,55 · gelb |
| T+12:00 | Seismisches Ereignis M1.8 nahe section-4 | Score 0,90 · **orange** → Empfehlung: Crew abziehen (Entscheidung beim Menschen) |

Gewichte und Schwellwerte sind Demo-Werte (`SafetyRiskAgent.Assess`), keine echten TARP-Werte.

## Nächste Schritte

1. Exclusion Zone Controller und Safety Envelope (deterministisch, nur einschränkend)
2. Fleet Dispatch mit festen Routen, inkl. abgelehnter Route über `section-5-ramp` (Akt 3)
3. Maintenance (fan-4b) und Shift Planning (Ermüdungsregel)
4. Blazor-Server-UI: Minenkarte, Agenten-Feed, Safety-Officer-Inbox, Regie-Panel
5. Methan-Szenario für Rückfragen
