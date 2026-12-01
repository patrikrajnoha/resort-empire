# First-wave hints

A new profile opens on the island. Captain Summer welcomes the player and introduces the buildings while the island is softly dimmed and the HUD is hidden. The camera zooms towards Reception, pans past Restaurant and Beach Bar, and returns to the island overview. Only the current building gets an arrow. With reduced motion, the arrows still advance in order and the camera remains still.

The HUD returns when Summer and the animated hand point to **NEXT**. Open and close **Wave Forecast** to continue to Worker practice. The camera focuses on a staffed building with a legal transfer to the vacancy. The tutorial compares forecast needs per seat and chooses randomly among the least busy sources that are no busier than the vacancy. One tap opens **Worker Allocation**, where the hand points to **Move from here**. Closing the sheet keeps the same target so the player can retry. A successful move from any valid source triggers Summer's explanation of service speed. **Skip** and **Start Wave** keep practice optional, and the tutorial advances automatically when no suitable source exists. The camera returns to the overview before the hand guides the player to **Start Wave**.

Immediately after the player starts Wave 1, a hand demonstrates how to swipe inward from the visible edge to open the tablet. The cue appears during the boat trip and for a few visible seconds after docking. It resumes after a pause or a panel that covered it, provided the tablet has not been opened. On the first open, the tablet explains Served, then Waiting and overload. Each explanation gets three seconds while the tablet is fully open and unobstructed. Queue status stays visible in the cards. After both explanations, Rio can explain what to do about a real queue. Rio names the service to tap if its Worker is missing, or explains that a seat needs to open. Each explanation appears once per session in Wave 1. When the tablet is closed, the first wait at an unstaffed service or a sustained bottleneck can bring up Rio's tablet cue once.

- **Missing Worker:** as soon as a guest is waiting, the service row invites the player to tap it to move a Worker.
- **Full seats:** the service row shows how many guests are waiting and how many seats are occupied.
- **Card colors:** amber highlights the full card while guests are waiting. A stronger red tint flags a bottleneck. When the queue clears, the card returns to its normal color.
- **Worker moved:** the Worker sheet confirms which building speeds up and which slows down. The tablet shows when a service is recovering.
- **Wave complete:** the existing results screen shows performance and handles the reward. The tablet lessons finish when the player claims their first reward.
- **Between waves:** Rio uses the result to explain why guests waited. For an unstaffed queue, Rio suggests moving a Worker. For a queue at a staffed building with full seats, Rio names that building and explains how more seats can help. If its upgrade is affordable, the same building gets a brief hand cue back on the island.
- **After the first reward:** Summer focuses on an owned building with an available next level and the hand demonstrates a double tap. **Building Info** shows the current and next service capacity. The player can close the details or continue without buying an upgrade. The camera returns to the overview. The profile records the lesson when it starts.
- **New plots:** when the Pool or Bungalows become available, Rio explains how to build them and how to return to the offer via the plot's + marker. Each plot tip is shown once per profile.
- **Building details:** between waves, double-tapping a building or its island marker opens its detail panel. It compares the current and next level sprites, seats, and cost, and offers Move Worker as a separate action. A committed upgrade reveals the new island sprite through a brief puff of smoke, a progress bar, and a small scale animation.

## Island indicators

Between waves, tap **NEXT: X NEEDS** to see the upcoming wave's scripted demand by owned service and the total. **NEEDS** replaces **GUESTS** because the total counts service requests. The forecast excludes unexpected demand such as Sudden Rush. Opening and closing the panel leaves gameplay and saves untouched. It refreshes when ownership changes and closes when the wave starts.

Tap Coins, Energy, Resort Value, or the current wave status in the island HUD to ask Rio what it means. Tap the same indicator again to dismiss the explanation. The Prototype hides the preview-only VIP indicator. The guide explains that VIP visits are planned for a later version.

## Captain Summer’s Resort Guide

Open **Pause → Settings → How to Play** at any point in the resort. The guide explains the forecast, the needs served by each building, Workers, the tablet, and rewards. **Turn Off Hints** saves the choice to the current profile. The guide remains available after the player turns off hints or completes Wave 1.

The hints use the supplied hand sprite, the existing perched Rio sprite, Rubik text, and a small rounded surface shared with the guide. Captain Summer appears in the guide header.

## Save behavior

The existing tutorial milestones handle older saves and preserve each profile's choice. The queue milestone records the first queue guidance presented to the player. Successful Worker practice is recorded with the existing progression checkpoints. A profile loaded after the first tour can start Wave 1 from the island directly. The first upgrade lesson uses the existing upgrade-location flag so a reload does not replay it. Existing wave resume and reward rules apply.

## QA

Play Mode covers the Forecast hand, Worker target selection, retrying after closing the sheet, selected and alternate Worker transfers, skipping practice, restoring the camera, the post-reward upgrade lesson, its saved flag, and the Wave 2 transition. The existing scenarios also cover the tablet sequence and real queue advice, moves during Wave 1, disabling hints, and claiming rewards once. For Android, verify touch and cutouts on hardware. Use a first-time-player session to measure the roughly two-minute comprehension target in SCRUM-40.
