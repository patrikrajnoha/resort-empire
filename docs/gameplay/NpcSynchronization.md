# Tourist NPC synchronization

The Resort scene runs regular scripted waves with individual tourists. The boat schedule
still releases 12, 18, 24, 26, 34, 40, 42 and 52 people over the authored arrival window.
`VisualGuestCount` is the number of people. For example, Wave 1 has 12 tourists and
22 service needs. Wave 8 has 52 tourists and up to 135 needs when all destinations are owned.

The wave simulation assigns the scheduled need releases to stable tourist IDs. A tourist
can have several visits and completes one at a time. The Wave 2 rush keeps its configured
timing and chooses the currently unstaffed building as before. Its potential visits are
assigned in advance so the tourists involved can finish them before returning to the boat.

| Phase | Simulation and presentation |
| --- | --- |
| On boat | The scheduled time and dock signal must be ready, and the tourist's first visit must have released. A tourist therefore never lands only to stand at a door waiting for demand. Only one tourist traverses the gangway at a time. |
| Traveling | The same tourist walks toward their next planned service, including before its demand releases. An early arrival stays at the approach until that need releases, checking their phone and taking photos meanwhile. Traveling visitors use neither a waiting spot nor an occupied seat in the counters. |
| Waiting | The visitor physically reaches the line before joining the building's FIFO. Authored slots are used first. Longer lines extend along existing paths and into separated, reachable positions. The queue retains its identities during Worker transfers. Guests check their phones, take photos and show feedback as their actual wait crosses the patience threshold. |
| Admitted | The person at the front leaves the line and reserves one available service position while walking to it. The reservation prevents a second admission from taking that position. |
| In service | Only a tourist who has reached the service position starts service and counts in the marker and Tablet occupancy. Completing service clears that position before the tourist leaves. |
| Departing | After their last need, the tourist visibly returns to the boat. A tourist who had a wait past the patience grace can show a departure bubble. The visitor is released at the boarding point, and the final wave result waits for everybody to board. |

Beach Bar guests take individual stools and use the drink animation, with the cat's stool
reserved on its authored levels. Restaurant guests use the existing approach, stairs and dining
visuals, including chairs added to cover the upgraded capacities. Pool guests use the lounger
layouts and the deck approaches. Reception and Bungalows figures enter at the authored
entrances. Reception guests come back out of the same front door and down its steps; the marker
behind Reception has no door in the artwork and is not used as an individual tourist's exit. Their artwork hides the interiors, so the occupied positions remain in the
gameplay count while the corresponding people are inside.

Service demand, service durations, Worker utilization, boost rules and reward formulas use
the existing configuration. Waiting for satisfaction starts on arrival at the line and ends
when the tourist is admitted and reserves a seat. The approach to that seat delays service
and can make the next person wait for capacity. Boarding can extend the time to results.

Active-wave checkpoints store the issued itinerary, current visit, queued and reserved needs,
progress, and the physical position and path needed to resume. Continuing from the menu
restores the boat at the dock and resumes the same tourists and future disembarkations. The
simulation and walking freeze on pause and app suspension. Existing in-progress saves
created before individual IDs were introduced can finish under their original presentation
rules. Newly started scripted waves in the Resort use individual tourists.

## Validation

The Resort-scene regression drives all eight scripted waves using the authored navigation,
layout and activity assets. It checks docking, unique arrivals and departures, occupied seats,
queue counts, upgrades, Worker reassignment, and a paused save/load through the local JSON
format. For a live check, compare the Bar and Restaurant markers to visible seats, open the
Tablet during a queue, then continue a saved wave and watch the last tourist board before
results appear.
