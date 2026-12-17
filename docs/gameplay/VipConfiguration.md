# VIP guest configuration

Static content for the four MVP VIP guest types and their service requests. This covers configuration only. Scheduling, request execution, UI, rating calculations, hiring and Spa purchase are separate tickets.

## Where things live

| What | Where |
|---|---|
| Data model and validation (pure C#, no Unity) | `Assets/_ResortEmpire/Scripts/Vip/` (`ResortEmpire.Gameplay.Vip` assembly) |
| Asset wrapper | `Assets/_ResortEmpire/Scripts/Integration/ResortVipConfig.cs` (menu: *Resort Empire/VIP Guest Configuration*) |
| Content | `Assets/_ResortEmpire/Data/Vip/PlaceholderVipGuests.asset` |
| Tests | `Assets/_ResortEmpire/Tests/Gameplay/EditMode/VipContentConfigTests.cs` |

Preview, Request Board and result systems should call `ResortVipConfig.CreateRuntimeConfig()`. It validates the content and returns an independent copy, so runtime code never modifies the shared asset. Look up a guest with `Get(VipGuestType)` and a request with `GetRequest(id)`.

## Model

- **Guest** (`VipGuestDefinition`): `Type`, unique `Id`, `DisplayName`, `Description`, `Promise`, `Difficulty`, `ArrivalNoticeSeconds`, `VisitDurationSeconds` and exactly 3 main requests plus 1 bonus request.
- **Request** (`VipRequestDefinition`): an `Id` unique within the guest, `Title`, `Description` and `Kind` (Main or Bonus). Requirements are kept in separate groups:
  - `Venue`: an ordinary building or the VIP-only **Spa**. A missing building gives a soft quality cap.
  - `RequiredStaff`: Managers (Receptionist, Chef, Bartender, Lifeguard, Bellhop) and Specialists (Butler, Captain). A missing role gives a soft quality cap. `RequiredManagers` and `RequiredSpecialists` split the list.
  - `MaterialsRequired`: consumable Materials. If they are missing, the request may become MISSING and offer Fix.
  - `RequiredDecor`: decoration content ids. If they are missing, the request may become MISSING and offer Fix.
  - Evaluation: `ProcessingSeconds`, `SatisfactionWeight`, `UnpreparedQualityCap`.
- There is no Worker field. VIP requests never use Worker allocation.
- Spa exists only as `VipVenue.Spa`. `BuildingId`, `NeedType` and the wave configuration are unchanged, and the Vip assembly does not reference Waves or Progression.

## Validation

`Validate()` and `Copy()` throw `ArgumentException` in these cases:

- **Missing data:** missing guests or requests, or an empty id, name or title.
- **Duplicates:** a duplicate VIP type, guest id, request id, staff role or decor id.
- **Wrong set of types:** any of the four VIP types is missing.
- **Wrong request mix:** a guest does not have exactly 3 main and 1 bonus request.
- **Unset or unknown enum values:** every enum reserves `0 = Unset`, so a value that was never authored cannot become valid content.
- **Bad numbers:**
  - negative Materials;
  - a processing time that is not positive or is longer than the visit;
  - a satisfaction weight that is not positive;
  - a quality cap outside (0, 1].
- **Not enough Spa content:** fewer than 2 VIP types have a Spa request.

## Placeholder status

**Every value in `PlaceholderVipGuests.asset` is a PLACEHOLDER.** This applies to request names, venues, roles, Materials, decor ids, timings and weights. The approved VIP content tables were not available. The asset sets `IsPlaceholderContent = 1`, and its descriptions start with `[PLACEHOLDER]`. Replace the values with the approved tables, then clear the flag.

Open dependencies:

- **SCRUM-16 (Manager/Specialist roster):** roles are referenced only by `VipStaffRole` identifiers.
- **SCRUM-17 (Materials):** only an amount is stored, and the wallet has no Materials yet.
- **Decorations:** there is no decor system yet, so decor is referenced by string id.
- **SCRUM-14 (buildings):** venues map to `BuildingId` through `VipVenues.TryGetWaveBuilding`.
