# SCRUM-52 Reputation verification

## VIP dependency and contract

The current branch has VIP preview, request-board and result presentation assets. The island hides its VIP entry, and the Debug Mode previews populate sample display data. AC7 remains **PARTIAL** because no gameplay service owns a completed VIP visit or publishes an authoritative successful outcome.

The future VIP service must record the active `ResortGameplayBootstrap.ProfileId` when it starts a visit and assign one nonempty `Guid` to that visit. Persist both with the visit, including its completion outcome, so a save restore or reward retry uses the same identities.

After confirming a successful outcome, between waves call `ResortGameplayBootstrap.TryClaimVipReward(profileId, visitId, succeeded: true)`. The profile must match the active resort, a positive `SuccessfulVipReputationReward` must be configured, and the phase must be `AWAITING_WAVE` or `UPGRADE`. Check the returned `ResortGameplayCommandResult`. If persistence failed or the phase was ineligible, retry with the same identifiers when safe. The existing reward ledger stores the claim and balance in one checkpoint, so replaying a successfully committed visit cannot credit it again. The future service should retain its pending completion until it can confirm the reward was applied, including when a retry reports that the claim already exists.

## Local persistence finding

The Windows checkpoint pipeline can intermittently fail at `JsonFileProgressionPersistence.Save` when `File.Replace` cannot remove the target file. A 60-profile diagnostic of the Pool setup completed 32 profiles. The other attempts hit the same replacement error while opening an existing profile, starting a wave, claiming a reward, continuing after results or saving the tutorial tip. A controlled Windows file-share test denied replacement while the file was open without delete sharing and allowed replacement after the handle closed. The actual holder during the Unity runs is unknown.

Track this as a separate save-reliability finding for SCRUM-72 triage. The checkpoint writer is the same on the original baseline and SCRUM-52.

## Manual QA

Follow the [Debug Mode Reputation commands](DebugMode.md) to test the HUD, milestone boundary and local JSON reload in a temporary QA resort. The sample threshold in those instructions is for QA only. For a numbered slot or Firebase restore, use an isolated test profile and compare the saved Reputation and claimed reward IDs before and after restoring the same checkpoint.
