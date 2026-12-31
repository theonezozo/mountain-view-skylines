# Documentation

The [project README](../README.md) says what the repository holds and how to use it. These pages go into the
detail. Paths in code spans, such as `deliverables/v7/`, are relative to the repository root.

## Using the repository

- [Playing](playing.md): loading the delivered city, restoring it from the repository backup and what its
  verification showed.
- [Rebuilding](rebuilding.md): building the city again from public data, the reports the importer writes and the
  tests.
- [Importer requests](mod-requests.md): the importer's one-shot requests, from verification and repairs to the
  crime, airport and metro soaks.
- [Keeping logs small](logs.md): how the importer's logs are kept small and archived.

## How the city is made

- [Generation plan](generation-plan.md): what the generated plan contains: roads, the assets chosen for
  services and buildings, waste, power and transit, and the official zoning mask.
- [Accuracy limits](accuracy-and-limits.md): where the city departs from the real Mountain View.
- [Data sources and attribution](data-sources.md): where the data comes from and under what terms.

## History

- [Correction rounds](rounds/README.md): how the first delivery was corrected and extended in six rounds, with
  the table of every delivered save.
