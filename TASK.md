# TASK.md — SHIELDS Gameplay Polish Follow-up

Read `CLAUDE.md`, `SHIELDS_RULES.md`, and inspect the CURRENT implementation after the previous gameplay presentation polish pass.

This is a small follow-up polish task.

Do not rewrite working systems.
Do not change gameplay rules.
Do not commit anything.

Implement only the following changes.

---

# 1. SHRINK CARD HIGHLIGHT / SELECTION OUTLINE

During the initial Shield-selection phase, the glowing/highlight border around selectable cards is currently too large.

In the current presentation, adjacent card highlights overlap each other.

Reduce the size of the highlight outline substantially.

Goal:

- highlight still clearly communicates which card is interactable/hovered
- outline sits closely around the physical card
- neighboring highlights do NOT overlap
- no giant glow rectangle around cards

The current card dimensions are approximately:

`0.063 × 0.088`

The highlight should only extend a small amount beyond the physical card boundary.

Inspect the current `CardView/Highlight` implementation and tune it visually rather than changing card spacing.

Do NOT move the actual cards to solve this.

Apply the corrected highlight sizing consistently anywhere the same card highlight is used.

Preserve:

- hover behavior
- targeting
- interaction
- collider dimensions
- card artwork

---

# 2. ALL CARD DRAWS USE THE LEFT HAND

From now on, the player's LEFT hand should be the primary hand used to draw cards from the center deck.

This applies consistently to gameplay card-draw animations, including:

- initial card interactions where a hand draw animation is used
- Attack draw
- Replace Shield draw
- first Charge draw
- second Charge presentation
- any equivalent normal deck draw animation

The RIGHT hand should remain available for actions such as:

- weapon holding
- weapon aiming
- firing
- other existing right-hand-specific gameplay presentation

The visual principle should be:

`LEFT HAND = card/deck interaction`

`RIGHT HAND = weapon/action interaction`

---

# 3. FIRST CHARGE MUST ALSO USE LEFT HAND

The previous polish moved Charge storage to the player's LEFT side, but First Charge still uses the right hand and reaches awkwardly across the body.

Fix this.

First Charge sequence should now be:

1. LEFT hand reaches toward center deck
2. LEFT hand draws the face-down Charge card
3. card moves to the player's LEFT-side Charge position
4. LEFT hand finishes the existing Charge placement animation cleanly
5. Charge card keeps the existing flame effect

Do not change Charge privacy or authoritative draw timing.

---

# 4. PRESERVE EXISTING HAND ANIMATIONS WHERE POSSIBLE

Reuse the existing procedural hand animation / pose system.

Do NOT:

- rebuild the hand rig
- modify finger weights
- reimport hand FBXs
- change existing emotes
- replace the final hand meshes

Only change which hand performs card-draw presentation and adjust required animation paths/poses.

Mirror or adapt existing draw animation logic cleanly if possible instead of duplicating large amounts of code.

---

# 5. SECOND CHARGE — IMPROVE HAND FIRE

The current second-Charge targeting pose is working:

- two Charge cards are on the player's left
- left hand rests on them
- right hand aims the weapon

However, the flame on the left hand is currently too weak/subtle.

The desired effect is stronger:

The LEFT HAND itself should visibly look engulfed by the SAME Charge flame effect used around the Charge cards.

It should look like the Charge fire has wrapped around / spread over the hand.

---

# 6. REUSE THE EXISTING CHARGE FLAME EFFECT

First inspect exactly how the current Charge-card flame effect is implemented.

If technically practical, reuse that SAME existing effect around the hand.

Preferred result:

- flame surrounds the hand volume
- flame follows the hand while it moves
- flame is clearly visible from normal gameplay camera distance
- flame feels visually consistent with the Charge cards
- hand remains readable inside the effect

Do NOT simply make the hand emissive or turn the hand into a glowing white object.

We specifically want the existing Charge-flame visual language around the hand.

---

# 7. HAND-FIRE SHAPE / PLACEMENT

If the Charge flame effect can be safely reused:

attach/configure it so it visually surrounds the hand rather than appearing as one small particle point.

It may require:

- scaling the existing effect
- adjusting particle shape/volume
- adjusting local position
- adjusting orientation
- using a hand-sized emission volume
- using one or more instances of the existing effect if that is the cleanest solution

The final result should roughly follow the size/shape of the hand.

Do NOT make an enormous fireball that hides:

- the hand
- the Charge cards
- nearby table cards

Keep it controlled but clearly stronger than the current implementation.

---

# 8. IMPORTANT FALLBACK

Do not destabilize the working Charge effect system just to force the hand-fire improvement.

If the existing Charge flame implementation cannot reasonably be wrapped around the hand without:

- breaking the effect
- changing shared Charge-card visuals
- creating major duplicated systems
- causing bad particle behavior
- requiring risky shader/VFX rewrites

then LEAVE THE CURRENT HAND FIRE IMPLEMENTATION UNCHANGED.

Report the limitation clearly in the final report.

Do not replace it with a worse approximation.

The working Charge-card flame is more important than this optional polish.

---

# 9. HAND FIRE LIFETIME

If improved hand fire is implemented:

Start it when:

- second Charge enters target-selection state
- left hand reaches/rests on the two Charge cards

Keep it active while:

- left hand remains on the Charge stack
- player is selecting a target

Stop/cleanup when:

- target selected
- Charge resolves
- targeting cancelled
- action changes
- player dies
- match ends
- rematch/reset happens

No orphaned particle effects.

---

# 10. DO NOT CHANGE THE WORKING SECOND-CHARGE LOGIC

The previous implementation correctly preserves:

`target before authoritative second draw`

Do not change this.

The second face-down card shown before target selection remains PRESENTATION ONLY.

Do not touch:

- deck count behavior
- authoritative RNG
- privacy
- damage rules
- two-card throw behavior
- result comparison logic

---

# 11. VALIDATION

Manually verify:

## Initial Shield selection
- highlights are noticeably smaller
- neighboring card outlines no longer overlap
- selected/hovered card remains easy to identify

## Normal card draw
- LEFT hand performs deck draw
- right hand is no longer unnecessarily used for card drawing

## Attack
- LEFT hand draws the attack card
- RIGHT hand still handles weapon presentation

## Replace Shield
- LEFT hand draws the new Shield card
- existing replacement sequence still works

## First Charge
- LEFT hand draws and places Charge on player's left
- no awkward right-hand cross-body motion

## Second Charge
- LEFT hand works with Charge stack
- RIGHT hand aims weapon
- if technically practical, Charge flame clearly surrounds the left hand
- effect cleans up correctly

---

# 12. TESTS

Run the complete CURRENT EditMode test suite.

Do not assume a previous test count.

Do not weaken existing tests.

Add/update focused tests if the current architecture supports testing:

- Charge remains on player-left
- card draw presentation selects left hand
- second-Charge presentation does not affect authoritative draw timing
- cleanup still works

---

# 13. FINAL REPORT

Report:

1. files modified
2. old vs new card-highlight dimensions
3. how card draws were switched to left hand
4. confirmation First Charge now uses left hand
5. confirmation Attack still uses right hand for weapon
6. whether the existing Charge flame could be successfully wrapped around the hand
7. if yes, how it was implemented
8. if no, why it was intentionally left unchanged
9. manual validation results
10. tests
11. console result

Do not commit anything.


# ADDITIONAL TASK — Move Result Notification HUD Polish

Apply these changes on top of the current gameplay presentation implementation.

Do not redesign the existing move-result visuals.
The current center comparison presentation is visually good and should remain.

---

# 1. USE THE NORMAL SHIELDS HUD FONT FOR RESULT TEXT

The small text shown underneath the center move/result cards should use the SAME font family / TMP font asset already used by the normal SHIELDS HUD.

Examples:

- `8 DAMAGE`
- `BLOCKED`

Do not keep a separate/default TMP font for these labels.

Reuse the existing HUD font asset/style rather than importing or creating another font.

Preserve the current size hierarchy:
- cards are primary
- result text underneath is secondary/small

---

# 2. REMOVE "ELIMINATED" FROM MOVE RESULT TEXT

Currently lethal attacks can show something like:

`18 DAMAGE · ELIMINATED`

Remove the `ELIMINATED` suffix entirely.

A lethal attack should still only display:

`18 DAMAGE`

Do not append:
- ELIMINATED
- KILLED
- DEAD
- or any equivalent text

Death should remain communicated by the actual gameplay/death presentation and player HUD/state.

Examples:

Normal hit:
`8 DAMAGE`

Lethal hit:
`18 DAMAGE`

Blocked:
`BLOCKED`

Do not change authoritative death logic.

---

# 3. PROBLEM — ACTING PLAYER CANNOT SEE THE WORLD-SPACE RESULT

The current move-result comparison appears over the center deck/table.

This works well for spectators / other players looking toward the center.

However, while performing actions such as Attack or Charge, the acting player's camera is often aimed toward the target and camera movement is restricted.

Because of this, the acting player can miss the center-table result notification entirely.

Fix this with a local HUD duplicate.

---

# 4. LOCAL ACTING-PLAYER RESULT HUD

When the LOCAL player is the player who performed the move:

show the SAME move-result comparison as a screen-space HUD element near the bottom-center of that player's screen.

This local HUD result should visually mirror the existing center-table result:

Normal Attack:

`[ ATTACK CARD ] → [ SHIELD CARD ]`

with small text below:

`X DAMAGE`

Charged Attack:

`[ CHARGE 1 ] + [ CHARGE 2 ] → [ SHIELD ]`

with small text below:

`X DAMAGE`

Replace Shield:

`[ NEW SHIELD ] ↻ [ OLD SHIELD ]`

The local HUD version should use:

- the same final card artwork
- the same arrow/swap symbols
- the same brightness treatment
- the same result data
- the same HUD font for small text
- approximately the same visual proportions

Do not create an unrelated simplified text-only notification.

---

# 5. ONLY THE ACTING PLAYER GETS THE SCREEN-SPACE DUPLICATE

Important:

The center-table/world result remains visible as it is now.

Additionally:

ONLY the local client whose player actually performed the action should receive the bottom HUD duplicate.

Other players should NOT receive this extra screen-space duplicate for someone else's action.

So:

Actor:
- center/world result still exists
- bottom-screen HUD duplicate also appears

Everyone else:
- center/world result only

Do not remove the shared center presentation.

---

# 6. LOCAL PLAYER IDENTIFICATION

Use the existing participant/client → seat mapping.

Do NOT assume:

`clientId == seat`

Determine whether the locally controlled participant is the acting player through the project's existing mapping/state architecture.

This must work in:

- offline
- host
- remote client

Bots never require a local HUD duplicate unless they somehow correspond to the local controlled participant, which normally they should not.

---

# 7. HUD POSITION

Place the local result near the bottom-center of the screen.

It should feel like part of the existing SHIELDS HUD.

Requirements:

- above the very bottom screen edge
- should not cover main interaction prompts
- should not cover the crosshair
- should not obstruct the center of the target/player being aimed at
- cards and numbers must remain readable at 1080p and 4K

Keep it compact.

Do not create a huge panel/background unless the existing UI language requires one.

Prefer transparent presentation consistent with the existing result display.

---

# 8. TIMING

The local HUD duplicate should appear and disappear in sync with the existing move-result presentation.

Do not create a second unrelated timer.

Reuse the same presentation/result lifecycle where possible.

The acting player should have enough time to read it during:

- Attack
- Charged Attack
- Replace Shield

It must clean up correctly when the presentation finishes.

---

# 9. DATA SOURCE

Do not calculate result values again inside the HUD.

Reuse the same already-published authoritative action result currently used by the center comparison.

This includes:

- attack card
- charge cards
- old/new Shield
- target Shield
- final published damage
- blocked state

There should be one result data source feeding both presentations.

Avoid duplicated gameplay logic.

---

# 10. DO NOT CHANGE WORKING CENTER PRESENTATION

The current center/table result presentation is approved.

Do not reposition or redesign it as part of this follow-up.

Only:

- change its small result text to the normal HUD font
- remove `ELIMINATED`
- add the local actor HUD duplicate

---

# 11. CLEANUP / EDGE CASES

Ensure the local HUD result disappears correctly if:

- action presentation completes
- player dies
- match ends
- rematch starts
- scene resets
- online snapshot/state correction occurs

No stale result card UI should remain on screen.

---

# 12. VALIDATION

Manually test:

## Normal Attack — local player acting
- center result appears
- same result also appears bottom-center on local HUD
- damage text uses normal SHIELDS HUD font
- no `ELIMINATED` text

## Normal Attack — another player acting
- center result appears
- NO bottom-screen local duplicate

## Charged Attack
- local actor sees:
  `[ card ] + [ card ] → [ shield ]`
  at bottom-center
- damage value matches center result
- lethal result still only says `X DAMAGE`

## Replace Shield
- local actor sees:
  `[ new ] ↻ [ old ]`
  at bottom-center

## Online
- only the actual local acting participant receives the screen-space duplicate

---

# 13. TESTS

Run the complete CURRENT EditMode test suite.

Add/update focused tests where appropriate for:

- lethal result text does not append `ELIMINATED`
- local acting participant receives HUD result
- non-acting local participant does not receive HUD result
- HUD uses the same published result data as the center presentation

Do not weaken existing tests.

Do not commit anything.

Report:
- files modified
- HUD font asset reused
- how local actor detection works
- local result HUD implementation
- removal of `ELIMINATED`
- tests
- console result