# Redundant stats in ability popups: for review

Decided 2026-12-20. **Groups 1 to 7 are applied; 8 and 9 stay.** The lists below are how the popups were
before. They come from all 267 ability assets, with no unit's bonuses applied.

- Groups 1 to 4 are rules in `AbilityTipView.DropRepeats`, so new abilities follow them too. A row comes back whenever
  the two numbers differ (an Etching that changes only one of them).
- Group 4: the SHIELDED rows on Tear Apart Reality and Anamnesis stay, since a shield can outlast a channel cut short.
- Group 5: one row stays (Hit chance vs). The MARKED popup beside it still explains both effects.
- Group 6 was a bug in the assets and is fixed there (see the group).
- Group 7: durations of 10,000s or more read "Whole battle" (`StatKinds.Format`); 99 or more Follow-ups and a summon of
  one have no row (`AbilityTipView.Build`).

## 1. The same stat listed twice

The ability prints a stat that the USE section already prints.

**Suggestion:** remove the second one.

| Ability | Row |
|---|---|
| EQUIPOSE (Revl) | Radius 12m is listed twice |
| Howling Lament (Howler) | Radius 30m is listed twice |
| Baneful Domain (Paradigm) | Radius 5.5m is listed twice |
| Glimpse Of Infinity (Paradigm) | Width 3m is listed twice |
| Collapsing Boundary (Fractal) | Max Channel 1.5s is listed twice |
| Savior (Tank) | Radius 7m is listed twice |

## 2. Travel distance equal to Range

The ability moves its user exactly its Range, so the number appears twice.

**Suggestion:** remove the distance row and keep Range. It would still appear whenever the two differ.

| Ability | Row |
|---|---|
| Distortion (Primavaeran) | Teleport Range 20m = Range |
| A Duet (Duelist) | Dash Distance 6m = Range |
| Conjecture (Duelist) | Dash Distance 9m = Range |
| Contempt (Duelist) | Dash Distance 9m = Range |
| Follow (Duelist) | Dash Distance 12m = Range |
| Gouge (Duelist) | Dash Distance 6m = Range |
| Graze The Precipice (Duelist) | Dash Distance 7m = Range |
| Lead (Duelist) | Dash Distance 12m = Range |
| Monostep (Duelist) | Dash Distance 4m = Range |
| Opening Theorem (Duelist) | Dash Distance 6m = Range |
| Summation (Duelist) | Dash Distance 7m = Range |
| Axe (Fighter) | Blink Distance 15m = Range |
| Blind Rampage (Forsaken) | Dash Distance 5m = Range |
| Collapse (Forsaken) | Dash Distance 10m = Range |
| Rampage (Forsaken) | Dash Distance 6m = Range |
| Overload (Paradigm) | Dash Distance 15m = Range |
| Crippling Pursuit (Sharpshooter) | Dash Distance 6m = Range |
| Massacre (Hedron) | Dash Distance 8m = Range |
| Conform (Strategist) | Dash Distance 100m = Range |
| Outburst (Stellation) | Dash Distance 8m = Range |

## 3. Duration equal to the status's own duration

A plain Duration (or Shield) row repeats the row named after the status.

**Suggestion:** remove the plain row and keep the named one.

| Ability | Row |
|---|---|
| Carapace (Matriarch) | Duration 3s = Shielded Duration, Carapace Duration |
| Exort (Forsaken) | Zone Duration 3s = Exort Duration |
| Flawed Divinity (Paradigm) | Duration 3s = Ascension Duration |
| Rampant Divinity (Paradigm) | Duration 3s = Ascension Duration, Rampant Duration |
| Wrathful Reflection (Strategist) | Duration 3s = Wrathful Reflection Duration |
| Wrathful Reflection (Strategist) | Shield (Wrathful Reflection) 35 = Shield |
| Sanctity (Tank) | Zone Duration 1.5s = Sanctity Duration |

## 4. Status duration equal to Max Channel

The status lasts as long as the channel can.

**Suggestion:** remove the status row. For the two SHIELDED ones (Tear Apart Reality, Anamnesis), check first that the shield should read as ending with the channel.

| Ability | Row |
|---|---|
| Tear Apart Reality (Primavaeran) | Shielded Duration 5s = Max Channel |
| Discompose (Sapentia) | Discomposed Duration 2s = Max Channel |
| ANAMNESIS (Map Objectives) | Shielded Duration 10s = Max Channel |
| Paranoia (Forsaken) | Paranoia Duration, Crippled Duration 1.5s = Max Channel |
| Withdrawal (Forsaken) | Withdrawal Duration 3s = Max Channel |
| True Inversion (Paradigm) | True Inversion Duration 2s = Max Channel |
| Withering End (Paradigm) | Withering Duration 2.5s = Max Channel |
| Dictation (Strategist) | Hastened Duration 2.5s = Max Channel |
| Gift of Thought (Strategist) | Hastened Duration 2.5s = Max Channel |
| Spatial Chrysalis (Strategist) | Voided Duration 2.5s = Max Channel |

## 5. MARKED: two rows with the same number

These are two real effects: attackers gain accuracy and the target loses Dodge. They always have the same value here.

**Suggestion:** your call. Merging them into one row loses the fact that both apply.

| Ability | Row |
|---|---|
| Marking Shot (Sniper) | Hit chance vs +25% and Dodge -25% (MARKED) |
| Phantom Strike (Fighter) | Hit chance vs +25% and Dodge -25% (MARKED) |
| Measurement (Forsaken) | Hit chance vs +25% and Dodge -25% (MARKED) |
| Destiny Closes In (Sharpshooter) | Hit chance vs +25% and Dodge -25% (MARKED) |
| Mark of Death (Sharpshooter) | Hit chance vs +40% and Dodge -40% (MARKED) |
| Ensnare (Sharpshooter) | Hit chance vs +25% and Dodge -25% (MARKED) |

## 6. Rows that together mean "can do nothing"

These rows were real effects, left by an old asset conversion. Statuses used to have one multiplier field each for action
speed, move speed, damage and strain cost. Unity fills a list entry added in the Inspector with zeros, and the conversion
to modifiers read each 0 as "x0". The conversion code was deleted on 2026-12-01, so it can't happen again. No other asset
has the four x0 modifiers.

**Done:** the modifiers are cleared on both. Perfect Edge's IMMOBILIZED also got the Rooted flag it never had: the x0
move speed was the only thing holding the target.

| Ability | Row |
|---|---|
| Perfect Edge (Fighter) | Action speed x0, Move speed x0, Damage dealt x0, Strain costs none (it can do nothing at all) |
| Mental Stutter (Paradigm) | Action speed x0, Move speed x0, Damage dealt x0, Strain costs none (it can do nothing at all) |

## 7. Values that say little

Very large numbers that stand for "no limit", and a count of one.

**Suggestion:** show "Whole battle" for the durations, and remove Follow-ups 99 and the Summoned 1 rows.

| Ability | Row |
|---|---|
| Praa's Hatred (Deliverance) | Follow-ups 99 (no real limit) |
| Desperate Ascension (Monarch) | Unstoppable Duration 1000000s (it lasts the battle) |
| Desperate Ascension (Monarch) | Shielded Duration 1000000s (it lasts the battle) |
| BROKEN ASCENSION (Map Objectives) | Broken Ascension Duration 100000s (it lasts the battle) |
| NEUROSIS (Forsaken) | Diverged Duration 100000s (it lasts the battle) |
| Fleuroe's Dynamis (Strategist) | The Fractal Summoned 1 |
| Karraerm's Hedron (Strategist) | The Hedron Summoned 1 |
| Ampre's Perfection (Strategist) | The Infinite Summoned 1 |
| Schaly's Convextion (Strategist) | The Stellation Summoned 1 |
| Termoul's Monolith (Strategist) | The Monolith Summoned 1 |

## 8a. Status that lasts for the windup

The row gives no number.

**Suggestion:** remove the UNSTOPPABLE ones where the description already says so; keep the rest, since they say when the status ends.

| Ability | Row |
|---|---|
| Hidden Strike | Hidden Duration |
| Mental Overload | Unstoppable Duration |
| ANAMNESIS | Unkillable Duration |
| BROKEN ASCENSION | Unstoppable Duration |
| Converge Realities | Unstoppable Duration |
| Fatebreak | Fated Duration |
| Perfect Edge | Immobilized Duration |
| The Endless Hunt | Fated Duration |
| Berserk | Unstoppable Duration |
| NEUROSIS | Unstoppable Duration |
| REGRESSION | Unstoppable Duration |
| SHATTERED MIND | Unstoppable Duration |
| Minutes Turn To Centuries | Fated Duration |
| Subjugate | Unstoppable Duration |

## 8b. Status that lasts while inside the area

The row gives no number.

**Suggestion:** keep. It is the only place the popup says the status ends on leaving.

| Ability | Row |
|---|---|
| Howling Lament | Hunted Duration |
| Abstract Decay | Decayed Duration |
| Temporal Misalignment | Fated Duration |
| Dereliction | Slowed Duration |
| Strange Axis | Strange Axis Duration |
| Counterpoise | Full Block Duration |
| Sanctity | Sheltered Duration |

## 9. Instant, and Target: Self

50 abilities show Recovery: Instant, 23 show Windup: Instant, and 50 show Target: Self.

**Suggestion:** hide Recovery: Instant. Keep Windup: Instant, because it tells the player there is no warning. Keep Target: Self.

- Recovery: Instant: Festival Of Colors (Deliverance), Perplexity (Deliverance), SPLIT THE MINDS (Deliverance), Stitch (Deliverance), Stratum (Abalith), Subduction (Abalith), Schism (Commune), Howling Lament (Howler), Carapace (Matriarch), Discompose (Sapentia), Mental Currents (Skirmisher), ANAMNESIS (Map Objectives), BROKEN ASCENSION (Map Objectives), Overwrite (Map Objectives), PURGE MINDS (Map Objectives), Converge Realities (Map Objectives), Clear and Steady (Duelist), Vindication (Duelist), Trance (Fighter), Mesmerize (Fighter), Unleashed Impact (Fighter), Wrath (Fighter), Berserk (Forsaken), Madness Spills Forth (Forsaken), NEUROSIS (Forsaken), Paranoia (Forsaken), Swarm (Forsaken), Greater Swarm (Forsaken), REGRESSION (Forsaken), SHATTERED MIND (Forsaken), Simplicity (Forsaken), Withdrawal (Forsaken), Wretched Visions (Forsaken), Avert Your Gaze (Paradigm), Flawed Divinity (Paradigm), Rampant Divinity (Paradigm), Spark (Paradigm), True Inversion (Paradigm), Crippling Pursuit (Sharpshooter), Flurry (Sharpshooter), Travel Along Axes (Strategist), Dictation (Strategist), Collapsing Boundary (Fractal), Gift of Thought (Strategist), Conform (Strategist), Grasp and Impel (Tank), Rupture (Tank), Headbutt (Tank), Dash (Universal), Suppress (Universal)
- Windup: Instant: Perplexity (Deliverance), Seek (Sapentia), Overwrite (Map Objectives), Delusion Of Victory (Duelist), Predestination (Duelist), Unleashed Impact (Fighter), Howling End (Forsaken), Wretched Visions (Forsaken), Avert Your Gaze (Paradigm), Cataclysm (Paradigm), Lance of Fate (Paradigm), Luminous Masses (Paradigm), Spark (Paradigm), Withering End (Paradigm), Worldpiercer (Sharpshooter), Travel Along Axes (Strategist), Dictation (Strategist), Beckon (Infinite), Rupture (Tank), Headbutt (Tank), Block (Universal), Dash (Universal), Suppress (Universal)

## Looked at and not redundant

Action speed, Move speed and Dash distance rows beside FATED, HASTENED, CRIPPLED and SLOWED. The status popups only say
"reduced" or "a burst of", and the amount differs per ability (FATED ranges from x0.1 to x0.5), so these rows are the only
place the number appears.
