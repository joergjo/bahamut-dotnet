# 0017 · Maintenance at L3: autonomous bookings within the envelope

Status: accepted · Date: 2026-11-20 (increment 23)

## Context

Improvement item 23: the Maintenance agent was L3 in name only. Every window it proposed waited for a person, and fan downtime, one of the capstone's success measures, had no source: it showed 0 / 0 in the KPI strip (decision 0016).

The item as written ("book when the fan's zone is green or yellow and empty") would have booked nothing in either show. Both failing fans are in a zone where a crew works, and once that zone is empty it is orange. Downtime would also have stayed 0 / 0, because the routine window (T+08:00:00) lies after the measured period. The user decided (2026-11-20):

- **Where:** act 2's routine window becomes the agent's own booking; no new scripted event.
- **Downtime:** planned against unplanned, over the fan's own horizon.
- **Override:** a person can cancel a booking, in Q&A mode only.

## Decision

- **Maintenance books routine work itself.** On rising vibration the agent proposes the window at the next shift change with the new decision type `autonomous` (`DecisionType.Autonomous`: an agent acts on its own once the envelope has checked it; a person can cancel). It books only once Safety Risk has rated the fan's zone, so the envelope, which judges by Safety Risk's levels, has them too (otherwise E4 would reject it live, where nothing orders events across processes). In the methane scenario that is the `risk.zone` the same vibration causes.
- **The envelope checks bookings like routes**, with the same restrict-only stance: E6 (Maintenance switched off), E4 (no or untrusted risk levels, unknown zone, empty window), then E8 (locked zone), E9 (orange or above), E10 (people in the zone during the window; a crew there now counts until its shift ends, `ShiftCalendar`). It publishes `envelope.maint.verdict` (`MaintenanceVerdict`, a sibling of the fleet's `EnvelopeVerdict`, so no fleet consumer has to tell the two apart) and, approved, the window unchanged on `maint.window.booked`, like `fleet.cmd.approved`.
- **A rejected booking goes to a person**: the same window as a `human-decision` proposal, with the envelope's reason.
- **Re-entry into an orange zone stays a person's decision.** Bringing the window forward into an orange, empty zone is still a proposal for a person; approved, it replaces the booking (`supersedes`); rejected (act 4), the booking stands.
- **A person can cancel a booking:** `human.command` `cancel-booking` with the window's id (`HumanCommand.Item`, left out of the JSON when null so earlier commands read as before). It counts only from a people's source (decision 0015). Maintenance drops the booking and proposes nothing more for that fan in this run.
- **Fan downtime, planned against unplanned** (decision 0016, `KpiMeter`): one rule for both runs. A fan with rising vibration fails 10 h after its first rising reading and is out for 4 h (demo values, `KpiMeter.FanFailsAfter`, `FanRepair`), unless a planned window (booked by the envelope or approved by a person) starts before that; a planned window counts its whole length. The tile shows these minutes over the fan's horizon, not the show's period. The radio baseline has no Maintenance, so its fan is expected to fail.

## Consequences

- Act 2's routine window is one activity line ("Maintenance · Booked: service fan-4b at the shift change", the proposal merged with its verdict like a route) and a callout ("booked for the shift change"); no card and no "later" line. The fan tile reads 120 / 240 in both scenarios.
- Two more envelope events in act 2 renumber every later `safety-envelope-` id by two, and Fleet Dispatch's hand-over recommendations cite verdict ids, so their input hashes and rationale cache keys changed (the golden logs list them).
- The control room offers **Cancel booking** on a selected booking in Q&A mode (`ModeControls.CancelBooking`), and Ask has presets for a booking.
- Known limitations: a booking is judged once, when it is made; a zone that turns orange or is locked before the window starts does not cancel it (the methane scenario's section-2 is locked from T+10:00, its booking is for T+08:00:00). Nothing executes a window in the demo, so a booked window does not take the fan out of service for Safety Risk, and E10 does not know the next shift's roster.

## Implementation notes (increment 23)

- The verdict shows only as part of the booking's activity line (decided at implementation, like routes); its rule tooltip reads "E8–E10" for an approval (`RuleText.BookingChecks`).
- Prompt `maintenance/v4` adds who decides ("the agent books it itself once the safety layer has checked the booking; a person can cancel it", or "a person approves the window"); gemma4:26b repeats it in its texts.
- Ask's effect line for a booking says a person can cancel it. The cancel line ("Cancelled Maintenance's booking") builds on the booking (`FeedEntry.Decides`), so selecting it highlights the booking.

## Implementation notes (increment 34, bookings stay within the envelope)

Improvement item 34 lifts the limitation that a booking is judged only once. Decided with the user (2026-11-22):

- **A lock withdraws a booking; orange alone does not.** Withdrawing on orange as well would take back the main show's act 2 booking at T+12:00, one minute after it was made (section-4 is orange until T+27:00, the window is at T+08:00:00) and undo act 4's "the booking stands". A lock is the controller's hard stop; a level comes and goes hours before the window.
- **At the window's start the booking is checked again** with E8–E10 (locked, orange or above, people in the zone). Passed, it stands and the envelope no longer watches it. Neither show reaches a window's start (both runs end at T+1:30:00 or earlier), so only tests show it.
- **The fan stays in service during a window** (the item's optional part is left out): nothing executes a window in the demo.

How it works:

- The envelope keeps the bookings it approved (`EnvelopeState.Bookings`). After every event it withdraws each booking whose zone is locked, from the envelope's own copy of the controller's state (increment 38, so the methane reading or a person's stop-work withdraws it before the controller's `zone.lock` arrives) or from that `zone.lock`; on a clock tick at or after a window's start it runs E8–E10 (`ZoneChecks`, shared with `CheckBooking`). It publishes `maint.window.withdrawn` (`MaintenanceWithdrawal`: window id, equipment, zone, start, the broken rules), once per booking.
- A switched-off agent or untrusted risk levels (E6, E4) withdraw nothing: they stop new bookings, and the envelope only judges the zone. A person's cancel-booking drops the booking; so does a person's approval of a window that supersedes it (the brought-forward repair, tracked in `EnvelopeState.Replacing`); a rejected repair leaves it standing, so a later lock still withdraws it.
- Maintenance hands a withdrawn booking to a person as it does a rejected one: the same window as a `human-decision` proposal that supersedes it, with the withdrawal as evidence. It takes withdrawals only from the envelope. `FanWindow.BookingId` keeps the booked window's id, because a brought-forward proposal takes `ProposalId`; this also lets a person cancel a booking after rejecting its repair, which before matched the repair's id and did nothing.
- The control room: the withdrawal is its own activity line ("Booking withdrawn: service fan-2a at the shift change, …", rule E8, warning tone), builds on the booking (`FeedEntry.Decides`), and replaces the fan's callout ("booking withdrawn by the safety layer"); the window Maintenance then hands to a person keeps that callout. A withdrawn booking offers no Cancel booking. Fan downtime (`KpiMeter`) drops a withdrawn booking from the planned windows.
- Methane scenario: the gas reading at T+10:00 withdraws fan-2a's booking; nobody decides the window in the show, so its fan tile reads 240 / 240 (was 120 / 240). One more envelope event renumbers every later `safety-envelope-` id there by one. The main scenario is unchanged.
- Tests: `BookingWithdrawalTests` (lock from the reading, the controller's lock and a person's stop-work; once only; orange, people, switches and ticks before the start withdraw nothing; E9 and E10 at the start; cancel and an approved repair end a booking, a rejected one does not; both golden logs; the plain line), `MaintenanceTests` (the hand-over to a person; cancel after a rejected repair), `KpiTests`. Mutation checks: without the lock check six tests fail, without the start check one.
