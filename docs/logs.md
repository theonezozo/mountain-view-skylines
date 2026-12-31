# Keeping logs small

Early builds left `build/` at 1.7 GiB, including one 1.4 GiB log. About 98% of the
log bytes were one pair of warnings repeated on every frame: the game re-enables
its Depth of Field camera effect each frame, and that shader is unsupported on
macOS/Metal.
While the importer is running a request it now removes that effect from the
camera (your saved graphics settings are not touched). It also gzips the previous
`run.log` to `logs/run-<UTC time>.log.gz` beside it on the next launch and keeps
the newest 20.

Logs that earlier launches left in `build/` can be shrunk with
`scripts/logs.py` (standard library only). Quit the game first; `--dry-run`
changes nothing and may be run at any time.

```bash
python3 scripts/logs.py archive --dry-run   # show what would change
python3 scripts/logs.py archive             # compact the newest logs, archive the rest
python3 scripts/logs.py compact FILE...     # compact individual .log/.log.gz files in place
```

Compacting keeps the first three copies of every exactly repeated log record
(`--copies` changes this), in their original order, and drops later copies.
Each omission is counted in an inline marker and a summary at the end of the
file, so no distinct line is lost. `archive` leaves the five newest logs in
place (compacted) and moves every older `.log`, `.log.gz` or top-level `.txt`
dump of at least 64 KiB to `build/archive/<name>-<modified time>.gz`. It records
each move in `build/archive/INDEX.tsv` with the sizes, omitted record count,
SHA-256 of the original, and a `duplicate_of` entry for byte-identical copies,
which are stored once. A replacement is read back and checked before its
original is deleted. Screenshots, `.tsv`/`.xml` analytics, snapshot folders and
save backups are never touched.
