#!/usr/bin/env python3
"""Keep the game's logs small: omit repeated records and archive old logs.

Unity writes each message as a record: the text, a stack-trace line (a single
space when there is none), a ``(Filename: ...)`` trailer and a blank line. One
unsupported image effect once repeated two such records every frame and grew a
single log past a gigabyte. ``compact`` keeps the first copies of every repeated
record and counts the rest. ``archive`` also moves older logs from ``build/`` into
``build/archive/`` as compacted, compressed files listed in ``INDEX.tsv``.
Nothing is deleted until its replacement has been read back and verified.
"""
import argparse
import csv
import gzip
import hashlib
import os
import re
import stat
import subprocess
from collections import deque
from contextlib import contextmanager
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[1]
ARCHIVE = "archive"
INDEX = "INDEX.tsv"
COLUMNS = ("archived_at", "source", "archive", "original_bytes", "compacted_bytes", "archive_bytes",
           "omitted_records", "sha256", "duplicate_of", "original_modified")
TRAILER = b"(Filename:"
STACK = b" \n"
NEWLINE = b"\n"
# Mono frames ("  at Type.Method () ...") and Unity frames ("UnityEngine.Debug:Log(Object)")
FRAME = re.compile(rb"  at |[\w.<>+`$]+:[\w.<>+`$]+\(")
MARK = b"[logs.py] "
HEADER = MARK + b"compacted log: the first %d copies of each repeated record are kept, later copies are omitted\n"
COMPACTED = MARK + b"compacted log:"
COPIES = 3
RECENT = 5
MIN_SIZE = 64 * 1024
MAX_KEYS = 1_000_000
WINDOW = 64
SUMMARY_ROWS = 100
LABEL = 160


@dataclass
class Stats:
    lines: int = 0
    records: int = 0
    omitted: int = 0
    omitted_lines: int = 0
    omitted_bytes: int = 0
    untracked: int = 0


class Writer:
    """Passes bytes to a stream while recording their size and SHA-256."""

    def __init__(self, stream):
        self.stream = stream
        self.digest = hashlib.sha256()
        self.size = 0

    def write(self, data):
        self.digest.update(data)
        self.size += len(data)
        return self.stream.write(data)


def label(unit):
    for _, line in unit:
        text = line.strip()
        if text:
            return text.decode("utf-8", "replace")[:LABEL].encode("utf-8")
    return b"(blank line)"


def message_start(unit, stack):
    """Index of the first line of the message block that ends just before the stack line at ``stack``.

    A one-line message starts on the line before ``stack``. An exception starts on the header line
    above its run of stack frames.
    """
    start = stack - 1
    while start > 0 and FRAME.match(unit[start][1]):
        start -= 1
    return start


def compact_lines(lines, write, copies=COPIES, max_keys=MAX_KEYS, window=WINDOW):
    """Write a compacted copy of ``lines`` (newline-terminated bytes) with ``write``.

    A record is a message with its ``(Filename: ...)`` trailer, or a lone line that the engine
    printed without one. The first ``copies`` copies of each record are written; identical later
    ones are omitted and counted, so every distinct record is kept and the order is preserved.
    Records that arrive while ``max_keys`` distinct records are already tracked are kept too.
    """
    stats = Stats()
    counts = {}
    omitted = {}
    pending = deque()
    unterminated = False
    write(HEADER % copies)

    def emit(unit):
        nonlocal unterminated
        stats.records += 1
        text = b"".join([line for _, line in unit])
        key = hashlib.blake2b(text, digest_size=16).digest()
        seen = counts.get(key)
        if seen is None:
            if len(counts) < max_keys:
                counts[key] = 1
            else:
                stats.untracked += 1
        else:
            counts[key] = seen + 1
            if seen >= copies:
                row = omitted.get(key)
                if row is None:
                    row = omitted[key] = [0, unit[0][0], label(unit)]
                    write(MARK + b"omitting further identical copies of: %s (first omitted at original line %d)\n"
                          % (row[2], row[1]))
                row[0] += 1
                stats.omitted += 1
                stats.omitted_lines += len(unit)
                stats.omitted_bytes += len(text)
                return
        write(text)
        if text[-1:] != NEWLINE:
            unterminated = True

    def close(blank):
        unit = list(pending)
        pending.clear()
        trailer = len(unit) - (2 if blank else 1)
        start = message_start(unit, trailer - 1) if trailer >= 2 and unit[trailer - 1][1] == STACK else 0
        for item in unit[:start]:
            emit([item])
        emit(unit[start:])

    awaiting_blank = False
    number = 0
    for line in lines:
        number += 1
        if awaiting_blank:
            awaiting_blank = False
            if line == NEWLINE:
                pending.append((number, line))
                close(True)
                continue
            close(False)
        pending.append((number, line))
        if line.startswith(TRAILER):
            awaiting_blank = True
        elif len(pending) > window:
            emit([pending.popleft()])
    if awaiting_blank:
        close(False)
    while pending:
        emit([pending.popleft()])
    stats.lines = number

    if unterminated:
        write(NEWLINE)
    write(MARK + b"omitted %d of %d records (%d lines, %d bytes)\n"
          % (stats.omitted, stats.records, stats.omitted_lines, stats.omitted_bytes))
    rows = sorted(omitted.values(), key=lambda row: -row[0])
    for count, first, text in rows[:SUMMARY_ROWS]:
        write(MARK + b"  %d x %s (first omitted at original line %d)\n" % (count, text, first))
    if len(rows) > SUMMARY_ROWS:
        write(MARK + b"  ... and %d more repeated records\n" % (len(rows) - SUMMARY_ROWS))
    if stats.untracked:
        write(MARK + b"  %d records were kept without being counted because the table of distinct records was full\n"
              % stats.untracked)
    return stats


def open_log(path):
    return gzip.open(path, "rb") if path.suffix == ".gz" else open(path, "rb", buffering=1 << 20)


def is_compacted(path):
    with open_log(path) as stream:
        return stream.readline().startswith(COMPACTED)


@contextmanager
def create(path, compressed):
    with open(path, "wb") as raw:
        if compressed:
            with gzip.GzipFile(filename="", fileobj=raw, mode="wb", compresslevel=9, mtime=0) as packed:
                yield Writer(packed)
        else:
            yield Writer(raw)


def verify(path, compressed, writer):
    """Read ``path`` back and require exactly the bytes ``writer`` was given."""
    digest, size = hashlib.sha256(), 0
    with (gzip.open(path, "rb") if compressed else open(path, "rb")) as stream:
        while chunk := stream.read(1 << 20):
            digest.update(chunk)
            size += len(chunk)
    if size != writer.size or digest.digest() != writer.digest.digest():
        raise RuntimeError(f"Verification failed for {path}; the original was left untouched")


def copy_times(source_status, target):
    os.chmod(target, stat.S_IMODE(source_status.st_mode))
    os.utime(target, ns=(source_status.st_atime_ns, source_status.st_mtime_ns))


def compact_file(path, copies=COPIES):
    """Rewrite ``path`` without repeated records; returns Stats, or None if it was already compacted or unchanged."""
    if path.stat().st_size == 0 or is_compacted(path):
        return None
    status = path.stat()
    compressed = path.suffix == ".gz"
    partial = path.with_name(path.name + ".partial")
    try:
        with open_log(path) as source, create(partial, compressed) as writer:
            stats = compact_lines(source, writer.write, copies)
        verify(partial, compressed, writer)
        if not stats.omitted:
            return None
        copy_times(status, partial)
        os.replace(partial, path)
        return stats
    finally:
        partial.unlink(missing_ok=True)


@dataclass
class Entry:
    path: Path
    rel: PurePosixPath
    kind: str
    size: int
    mtime_ns: int


def find(build, min_size=MIN_SIZE):
    """Logs anywhere under ``build`` and top-level text dumps (profiler samples, stack captures)."""
    entries = []
    for path in sorted(build.rglob("*")):
        rel = PurePosixPath(path.relative_to(build).as_posix())
        if rel.parts[0] == ARCHIVE or path.is_symlink() or not path.is_file():
            continue
        if path.name.endswith((".log", ".log.gz")):
            kind = "log"
        elif len(rel.parts) == 1 and path.suffix == ".txt":
            kind = "dump"
        else:
            continue
        status = path.stat()
        if status.st_size >= min_size:
            entries.append(Entry(path, rel, kind, status.st_size, status.st_mtime_ns))
    return sorted(entries, key=lambda entry: (entry.mtime_ns, str(entry.rel)), reverse=True)


def sha256_file(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        while chunk := stream.read(4 << 20):
            digest.update(chunk)
    return digest.hexdigest()


def stamp(mtime_ns):
    return datetime.fromtimestamp(mtime_ns / 1e9, timezone.utc).strftime("%Y%m%d-%H%M%S")


def destination(archive, entry):
    """A unique archive path; the timestamp keeps reused log names, like game-build.log, apart."""
    name = entry.rel.name[:-3] if entry.rel.name.endswith(".gz") else entry.rel.name
    stem, extension = os.path.splitext(name)
    folder = archive / entry.rel.parent
    target = folder / f"{stem}-{stamp(entry.mtime_ns)}{extension}.gz"
    for number in range(2, 1000):
        if not target.exists():
            break
        target = folder / f"{stem}-{stamp(entry.mtime_ns)}-{number}{extension}.gz"
    return target


def read_index(archive):
    """Original digest -> archive path for every archived file that is still present."""
    index = archive / INDEX
    known = {}
    if index.exists():
        with open(index, newline="") as stream:
            for row in csv.DictReader(stream, delimiter="\t"):
                if row["archive"] and (archive.parent / row["archive"]).exists():
                    known[row["sha256"]] = row["archive"]
    return known


def append_index(archive, row):
    index = archive / INDEX
    fresh = not index.exists()
    with open(index, "a", newline="") as stream:
        writer = csv.writer(stream, delimiter="\t", lineterminator="\n")
        if fresh:
            writer.writerow(COLUMNS)
        writer.writerow([row[column] for column in COLUMNS])


def human(count):
    value = float(count)
    for unit in ("bytes", "KiB", "MiB", "GiB"):
        if value < 1024 or unit == "GiB":
            return f"{value:,.0f} {unit}" if unit == "bytes" else f"{value:,.1f} {unit}"
        value /= 1024


def archive_entry(build, entry, digest, known, copies):
    archive = build / ARCHIVE
    row = dict.fromkeys(COLUMNS, "")
    row.update(archived_at=datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"), source=str(entry.rel),
               original_bytes=entry.size, sha256=digest,
               original_modified=datetime.fromtimestamp(entry.mtime_ns / 1e9, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"))
    if digest in known:
        row["duplicate_of"] = known[digest]
        append_index(archive, row)
        entry.path.unlink()
        return row, 0
    target = destination(archive, entry)
    target.parent.mkdir(parents=True, exist_ok=True)
    partial = target.with_name(target.name + ".partial")
    omitted = 0
    try:
        with create(partial, True) as writer, open_log(entry.path) as source:
            if entry.kind == "log" and not is_compacted(entry.path):
                omitted = compact_lines(source, writer.write, copies).omitted
            else:
                while chunk := source.read(1 << 20):
                    writer.write(chunk)
        verify(partial, True, writer)
        copy_times(entry.path.stat(), partial)
        os.replace(partial, target)
    finally:
        partial.unlink(missing_ok=True)
    size = target.stat().st_size
    row.update(archive=str(PurePosixPath(target.relative_to(build).as_posix())), compacted_bytes=writer.size,
               archive_bytes=size, omitted_records=omitted)
    known[digest] = row["archive"]
    append_index(archive, row)
    entry.path.unlink()
    return row, size


def archive(build, recent=RECENT, min_size=MIN_SIZE, copies=COPIES, dry_run=False, say=print):
    """Compact the ``recent`` newest logs in place and archive every older one."""
    entries = find(build, min_size)
    keep, old = entries[:recent], entries[recent:]
    before = sum(entry.size for entry in entries)
    after = 0
    if dry_run:
        for entry in keep:
            say(f"keep     {entry.rel} ({human(entry.size)})" + ("; compact in place" if entry.kind == "log" else ""))
        for entry in old:
            say(f"archive  {entry.rel} ({human(entry.size)})")
        say(f"{len(keep)} kept, {len(old)} to archive, {human(before)} in total")
        return
    for entry in keep:
        if entry.kind == "log":
            say(f"compacting {entry.rel} ({human(entry.size)})")
            stats = compact_file(entry.path, copies)
            if stats:
                say(f"  omitted {stats.omitted:,} of {stats.records:,} records")
        after += entry.path.stat().st_size
    (build / ARCHIVE).mkdir(exist_ok=True)
    known = read_index(build / ARCHIVE)
    for entry in old:
        say(f"archiving {entry.rel} ({human(entry.size)})")
        row, size = archive_entry(build, entry, sha256_file(entry.path), known, copies)
        after += size
        say("  duplicate of " + row["duplicate_of"] if row["duplicate_of"] else
            f"  {human(row['compacted_bytes'])} compacted, {human(size)} archived")
    say(f"{human(before)} of logs are now {human(after)}")


def game_running():
    return subprocess.run(["pgrep", "-x", "Cities"], capture_output=True).returncode == 0


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    commands = parser.add_subparsers(dest="command", required=True)
    compact = commands.add_parser("compact", help="omit repeated records from log files, in place")
    compact.add_argument("files", nargs="+", type=Path)
    keeping = commands.add_parser("archive", help="compact recent logs and archive older ones under build/archive")
    keeping.add_argument("--build", type=Path, default=ROOT / "build")
    keeping.add_argument("--recent", type=int, default=RECENT, help="newest files to leave in place (default: %(default)s)")
    keeping.add_argument("--min-size", type=int, default=MIN_SIZE, help="ignore smaller files (default: %(default)s bytes)")
    keeping.add_argument("--dry-run", action="store_true", help="show what would happen without changing anything")
    for command in (compact, keeping):
        command.add_argument("--copies", type=int, default=COPIES, help="copies of each repeated record to keep (default: %(default)s)")
    args = parser.parse_args(argv)
    if args.command == "archive":
        if not args.dry_run and game_running():
            raise SystemExit("Quit Cities: Skylines first; its log is still being written")
        archive(args.build, args.recent, args.min_size, args.copies, args.dry_run)
        return
    if game_running():
        raise SystemExit("Quit Cities: Skylines first; its log is still being written")
    for path in args.files:
        size = path.stat().st_size
        stats = compact_file(path, args.copies)
        print(f"{path}: " + (f"{human(size)} -> {human(path.stat().st_size)}, omitted {stats.omitted:,} of {stats.records:,} records"
                             if stats else "already compact"))


if __name__ == "__main__":
    main()
