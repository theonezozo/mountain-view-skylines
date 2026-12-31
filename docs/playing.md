# Playing

The generated save is written to:

```text
~/Library/Application Support/Colossal Order/Cities_Skylines/Saves/
```

Use **Load Game → Mountain View Recreation 20261213-181920**.
The city is saved paused, with 25 unlocked tiles. A byte-identical backup is in
`deliverables/v7/` (SHA-256 in `SHA256SUMS`), alongside genuine in-game
screenshots (re-encoded as JPEG to keep the repository small) and the
diagnostic reports of the save and of its separate reload run. The airport
soak in which a plane lands, boards and takes off stays in `deliverables/v5/`,
and the crime soak measurements of versions 2 and 3 in `deliverables/v3/`.
Earlier deliveries stay for comparison; [Deliveries](rounds/README.md#deliveries) lists each one with
the correction round that changed it.

To restore the repository backup, copy the `.crp` file from `deliverables/v7/`
into the game's `Saves` directory above, then select it in **Load Game**.

The saved city has no flooded or abandoned buildings; no electricity, water,
sewage, road-access or insufficient-service warnings; no building without power
or with a disabled network node;
and ample electricity, water and sewage capacity. After a further 16,384
simulation frames from a cold reload it still has none of those. The game's
ordinary transient notices do appear while it runs (2 crime and 3 deathcare
notices and no garbage when saved; 4 crime, 4 deathcare and no garbage after the
reload).
Verification requires that none of the garbage or deathcare notices belongs to a
building outside its service coverage, and that crime notices stay below 0.2% of
the completed buildings with every populated building within reach of a police
headquarters (see the [third correction round](rounds/03-crime-and-police.md)).
The game's own check flags one lot as invalid, when saved and again after the reload
(verification allows one per thousand homes, 11 here). No existing save is
overwritten. The generator is not required to load the finished city: all content
is native game data and assets from the installed game (including any required DLC).

The local mod is inert without an explicit `request.txt`. It refuses to
generate into an existing city. Existing Workshop settings are not changed;
generation uses the game's `-noWorkshop` launch option.
