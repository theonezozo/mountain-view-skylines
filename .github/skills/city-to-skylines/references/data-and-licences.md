# Data, licences and privacy

Public data only, with attribution, and nothing private in anything you write. `docs/data-sources.md` and the
License section of `README.md` are the Mountain View versions of what follows: copy their structure, replace their facts.

## Sources and what each requires

| Data | Source | Terms | What to do |
|---|---|---|---|
| Map | OpenStreetMap | ODbL. The derived `data/city.xml` is under ODbL too | Credit "OpenStreetMap contributors" with a link to openstreetmap.org/copyright. Record the request URLs in `data/sources.json`. Keep `data/cache/` out of git |
| Streets and zoning | The city's open-data or GIS service | Set by the city. Mountain View's are provided "as is" and the project says it is unofficial and not endorsed | Read the portal's terms. Record each layer's URL, query fields, feature count and retrieval time in `data/planning/sources.json`, which `fetch_planning` writes with Mountain View's attribution: replace it. Add the city's notice to the README |
| Elevation | Mapzen/AWS Terrain Tiles, from USGS 3DEP, GMTED2010 and SRTM | A courtesy notice | Keep the courtesy line in the README |
| Game | Paradox Interactive's trademark | Unofficial project, not endorsed | Never ship game assemblies: the mod compiles against the player's own install. A `.crp` needs the game (and any DLC it uses) to open, and the README should say so |
| Code | This repository, MIT | Keep the licence and its copyright notice | Add your own line; do not remove the original |

When you add a layer from a new source, add its row, its notice and its retrieval record in the same change.

## Being a good client

- The OSM map call and Nominatim both ask for an identifying `User-Agent` and a gentle rate. `fetch_geography.py`
  sleeps one second between tile requests; keep that, and change its User-Agent to name your project. Nominatim
  allows about one request a second and no bulk use, which `area.py --lookup` respects by making one call.
- Cache everything in `data/cache/` and do not re-download on every run.
- Never send local game data anywhere. The scripts only download public geography.

## Privacy

Ask the user in the interview whether anything must stay out of the repository: a home street, an address, a
personal email. Then:

1. **Never write it yourself.** Not in code, tests, docs, commit messages, branch names or PR text. Refer to "the
   street" or "the address". Importing public map data that happens to include such a place is a separate decision:
   unless the user says otherwise, treat it like any other street, and add a test that covers the whole class of
   shape (for example loops and cul-de-sacs) and not the one instance.
2. **Keep the terms out of the repository too.** If you scan for them, keep the list in a file outside the checkout
   and never print it.
3. **Check the identity.** Commit with the user's GitHub no-reply address. `git log --format='%an <%ae>' | sort -u`
   should show nothing personal.
4. **Scan before every push** the diff, the tracked files, the commit messages and the generated data under `data/` and
   `deliverables/`, which name every street and building.
5. **Publishing is the user's call.** Making a repository public, force-pushing and rewriting history each need their
   explicit approval. If history already holds something private, offer a fresh squashed history rather than
   rewriting a shared one.
