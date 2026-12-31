# Playing

A generated save lands in `~/Library/Application Support/Colossal Order/Cities_Skylines/Saves/`. Load it with
**Load Game → Mountain View Recreation 20261213-181920**. The city is saved paused, with 25 unlocked tiles.

To play the repository's copy instead, copy the `.crp` from `deliverables/v7/` into that folder and select it in
**Load Game**. It is byte-identical to the generated save (SHA-256 in `SHA256SUMS`) and sits beside genuine in-game
screenshots (re-encoded as JPEG to keep the repository small) and the reports of the save and of its separate reload
run. The airport soak, in which a plane lands, boards and takes off, is in `deliverables/v5/`, and the crime soaks of
versions 2 and 3 are in `deliverables/v3/`. Earlier deliveries stay for comparison;
[Deliveries](rounds/README.md#deliveries) lists each one with the correction round that changed it.

## What the verification showed

When saved, and again after a cold reload and 16,384 more simulation frames, the city has no flooded or abandoned
buildings; no electricity, water, sewage, road-access or insufficient-service warnings; no building without power or
with a disabled network node; and ample electricity, water and sewage capacity. The game's ordinary transient notices
still appear while it runs: 2 crime and 3 deathcare notices and no garbage when saved, 4 crime, 4 deathcare and no
garbage after the reload. Verification requires that no garbage or deathcare notice belongs to a building outside its
service coverage, that crime notices stay below 0.2% of the completed buildings and that every populated building is
within reach of a police headquarters (see the [third correction round](rounds/03-crime-and-police.md)). The game's
own check flags one lot as invalid, when saved and after the reload; verification allows one per thousand homes, 11
here.

## Safety

You do not need the generator to load the city: all content is native game data and assets from the installed game,
including any required DLC. The local mod does nothing without an explicit `request.txt`, refuses to generate into an
existing city, overwrites no save, and leaves your Workshop settings alone (generation uses the game's
`-noWorkshop` launch option).
