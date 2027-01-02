"""Builds semantic/seed/public-taxonomy.ttl, the taxonomy recommendations come from.

  hierarchy    Computer Science Ontology (CSO) 3.5, CC BY 4.0
  labels       Wikidata, CC0, in English and Romanian

CSO has no Romanian labels and some of its links to Wikidata are wrong, so the links are
not used. Each topic is looked up by name on Wikipedia instead, and is kept only when the
Wikidata entity of that article
  1. has a label in both languages,
  2. is called the same as the topic, by label or alias, and
  3. is not a species, a place or a person ("Java" is also an island).
What those rules let through by mistake is listed in LEFT_OUT.
Topics that are left out are skipped over, so their children attach to the nearest
ancestor that was kept.

Run it by hand to refresh the taxonomy; the result is committed. Needs only the
standard library. It takes about 20 minutes, because Wikipedia limits anonymous use.

Usage: python scripts/build-public-taxonomy.py
"""
import collections
import io
import json
import pathlib
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile

CSO_URL = "https://cso.kmi.open.ac.uk/download/version-3.5/CSO.3.5.nt.zip"
CSO_TOPIC = "https://cso.kmi.open.ac.uk/topics/"
ROOT = CSO_TOPIC + "computer_science"
# The two areas of computer science that no single Wikidata entity stands for.
AREA_TITLES = {
    "computer systems": ("Computer systems", "Sisteme de calcul"),
    "computer imaging and vision": ("Computer imaging and vision", "Imagistică și vedere computerizată"),
}
# Topics left out after reading the result: first those whose article is about something else
# ("son" stands for self-organizing networks), then those that are not about computing.
LEFT_OUT = """
    adaptive architecture, alamouti, avatar, broker, cfo, compression ratio, dash, degrees of
    freedom, dijkstra, document analysis, emi, ess, facsimile, functors, mamdani, markowitz,
    memetic, menage, meta-learning, non-binary, process, random access memories, ruby, simca,
    sins, son, stackelberg, strategic alignment, strategic game, tactile feedback, test pattern,
    testability, virtual lab, waterfall,

    16s rrna, active optics, adaptive cruise control, aerospace engineering, african american,
    air filters, air navigation, air traffic controller, alcatel, architectural acoustics,
    atomic clocks, automatic transmission, aviators, b2c, binoculars, biogeography,
    bioindicator, bolometers, bombs, brca1 protein, breakdown voltage, cantilever, carbides,
    chalcogenides, chinese characters, chromosome 8, chromosome aberrations, circular
    polarization, civil aviation, cladistics, closed-form expression, clutch, color photography,
    community of practice, conservation status, contracts, corporate governance, corundum,
    credit cards, customer retention, cytogenetics, diode lasers, direction finding, doppler
    radar, drawing, electrets, electric propulsion, electrical discharge machining, electrical
    energy, electromagnetic pulse, electromagnetism, electromagnets, emigration, endemism,
    energy crisis, energy policy, engineers, envisat, erbium, ethnicity, excimer, fixed wings,
    fleet management, fokker-planck equation, gear, genetic diversity, genetic drift, genetic
    loci, geography, grassmannian, higgs boson, hispanic, hispanic americans, holmium, home
    appliances, hydrophones, hypervolume, identification key, inbreeding, inbreeding depression,
    industrial design, industrial relations, inertial confinement fusion, intelligence analysis,
    investment strategy, iucn, iucn red list, karyotype, kuroshio, land mine, lathes, learning
    style, librarians, machinability, machining, magnetostriction, management science, marketing
    strategy, maximum power point tracking, meiosis, menaquinone, mergers and acquisitions,
    metal detectors, metamaterials, metaphase, meteosat, microsatellites, military satellites,
    mitogenome, multiplication, musculoskeletal disorders, music genre, musical instruments,
    natural selection, nomenclature, nonlinear optics, nuclear explosions, nuclear physics,
    ocean currents, operon, orthogonal polynomials, orthogonality, pareto principle, phone
    calls, phytogeography, population bottleneck, portfolio optimization, postsecondary
    education, power outage, pressurized water reactors, process engineering, purchasing, radio
    telescopes, reaction wheels, revenue, ring lasers, rna splicing, rolling element bearing,
    sex chromosomes, shipyards, silicon, social cost, social influence, social relations,
    spliceosome, standard model, stereopsis, strategic management, strategic planning,
    submersibles, subscription television, suction cup, supersymmetry, sustainable building,
    television networks, temporal frequency, thulium, tidal power, torus, transmittance,
    triangle inequality, trisomy, tuned mass dampers, value proposition, viral marketing, vision
    binocular, warehouses, wavelength, zoogeography
"""
OUTPUT = pathlib.Path(__file__).resolve().parents[1] / "semantic" / "seed" / "public-taxonomy.ttl"

HEADER = """\
# VoX public taxonomy: the concepts that recommendations come from.
#
# Generated by scripts/build-public-taxonomy.py. Do not edit by hand.
#
# Hierarchy: Computer Science Ontology 3.5, https://cso.kmi.open.ac.uk, CC BY 4.0,
#            reduced to the concepts that Wikidata names in both languages.
# Labels and definitions: Wikidata, CC0.
#
# It belongs to no user: every reader's scope includes it and no writer's scope does.

@prefix id:      <https://example.org/vox/id/> .
@prefix skos:    <http://www.w3.org/2004/02/skos/core#> .
@prefix dcterms: <http://purl.org/dc/terms/> .
@prefix xsd:     <http://www.w3.org/2001/XMLSchema#> .
@prefix wd:      <http://www.wikidata.org/entity/> .
@prefix prov:    <http://www.w3.org/ns/prov#> .
@prefix rdfs:    <http://www.w3.org/2000/01/rdf-schema#> .

# The shapes require a creator. No account resolves to this one, so nobody can own or
# edit the taxonomy.
id:vox-project a prov:Agent ; rdfs:label "The VoX project"@en , "Proiectul VoX"@ro .
"""


def fetch(url, form=None, accept="*/*"):
    """Returns the response body, waiting when the service asks for it."""
    data = urllib.parse.urlencode(form).encode() if form else None
    headers = {"User-Agent": "vox-taxonomy-builder/1.0", "Accept": accept}
    for _ in range(20):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, data, headers), timeout=90) as response:
                return response.read()
        except urllib.error.HTTPError as error:
            if error.code not in (429, 500, 502, 503, 504):
                raise
            time.sleep(int(error.headers.get("Retry-After") or 5) + 1)
    sys.exit(f"{url} kept refusing requests.")


def batches(items, size):
    items = sorted(items)
    return (items[i:i + size] for i in range(0, len(items), size))


def read_cso():
    """Returns {topic: names} and {topic: parents}, with synonyms merged into one topic."""
    text = zipfile.ZipFile(io.BytesIO(fetch(CSO_URL))).read("CSO.3.5.nt").decode("utf-8")
    triple = re.compile(r'<([^>]*)> <[^>]*[#/]([^>]*)> (?:<([^>]*)>|"(.*)"\S*) \.')
    rows = [match.groups() for match in map(triple.match, text.splitlines()) if match]

    main = {s: o for s, p, o, _ in rows if p == "preferentialEquivalent"}
    names, parents = {}, collections.defaultdict(set)
    for s, p, o, literal in rows:
        topic = main.get(s, s)
        if p == "label":
            # The main name first: it is the one looked up.
            group = names.setdefault(topic, [])
            group.insert(0 if s == topic else len(group), re.sub(r"\s*\(.*?\)", "", literal).strip())
        elif p == "superTopicOf" and main.get(o, o) != topic:
            parents[main.get(o, o)].add(topic)
    return names, parents


def entities_by_title(titles):
    """Follows each title, with its redirects, to a Wikipedia article and its Wikidata entity."""
    found = {}
    for batch in batches(titles, 50):
        query = json.loads(fetch("https://en.wikipedia.org/w/api.php", {
            "action": "query", "format": "json", "formatversion": "2", "redirects": "1",
            "prop": "pageprops", "ppprop": "wikibase_item|disambiguation", "titles": "|".join(batch)}))["query"]
        step = {r["from"]: r["to"] for key in ("normalized", "redirects") for r in query.get(key, [])}
        pages = {page["title"]: page.get("pageprops", {}) for page in query["pages"]}
        for title in batch:
            target, hops = title, 0
            while target in step and hops < 5:
                target, hops = step[target], hops + 1
            page = pages.get(target, {})
            if "wikibase_item" in page and "disambiguation" not in page:
                found[title] = page["wikibase_item"]
        time.sleep(2)
    return found


def read_wikidata(entities):
    """Returns {entity: {(kind, language): [texts]}}, without species, places and people."""
    texts = collections.defaultdict(lambda: collections.defaultdict(list))
    for batch in batches(entities, 250):
        query = """SELECT ?e ?p ?text WHERE { VALUES ?e { %s }
            VALUES ?p { rdfs:label skos:altLabel schema:description }
            ?e ?p ?text . FILTER (lang(?text) IN ("en", "ro", "mul"))
            FILTER NOT EXISTS { ?e wdt:P225|wdt:P625|wdt:P569 ?excluded } }""" % " ".join("wd:" + e for e in batch)
        answer = json.loads(fetch("https://query.wikidata.org/sparql", {"query": query},
                                  "application/sparql-results+json"))
        for row in answer["results"]["bindings"]:
            kind = re.split("[#/]", row["p"]["value"])[-1]
            texts[row["e"]["value"].rsplit("/", 1)[1]][kind, row["text"]["xml:lang"]].append(row["text"]["value"])
        time.sleep(1)
    # "mul" holds names that are the same in every language, such as JavaScript.
    for text in texts.values():
        for language in ("en", "ro"):
            if not text["label", language]:
                text["label", language] = text["label", "mul"]
    return texts


def comparable(name):
    """Ignores case, hyphens and a plural s: "knowledge graphs" is "Knowledge Graph"."""
    words = re.sub(r"[-–/]", " ", name.lower()).split()
    return " ".join(w[:-1] if len(w) > 3 and w.endswith("s") and not w.endswith(("ss", "us", "is")) else w
                    for w in words)


def select(names, entity_of, texts):
    """Applies the rules. Returns {topic: entity}, with one topic per entity."""
    kept, left_out = {}, set(" ".join(LEFT_OUT.split()).split(", "))
    for topic in sorted(entity_of):
        if names[topic][0].replace(",", "") in left_out:
            continue
        entity = entity_of[topic]
        text = texts.get(entity, {})
        if not (text.get(("label", "en")) and text.get(("label", "ro"))):
            continue
        called = {comparable(n) for kind in ("label", "altLabel") for n in text.get((kind, "en"), [])}
        if not any(comparable(name) in called for name in names[topic]):
            continue
        # Several topics can lead to one entity. The one that carries its label wins.
        exact = comparable(names[topic][0]) == comparable(text["label", "en"][0])
        if entity not in kept or exact and not kept[entity][1]:
            kept[entity] = (topic, exact)
    return {topic: entity for entity, (topic, _) in kept.items()}


def nearest_kept(topic, parents, kept):
    """The closest ancestors that were kept, going through the ones that were not."""
    found, seen, queue = set(), {topic}, list(parents[topic])
    while queue:
        ancestor = queue.pop()
        if ancestor in seen:
            continue
        seen.add(ancestor)
        if ancestor in kept:
            found.add(ancestor)
        else:
            queue.extend(parents[ancestor])
    return found


def nearest_area(areas, parents):
    """Returns {topic: area}, by the shortest path up; ties go to the first area by name."""
    children = collections.defaultdict(set)
    for topic, above in parents.items():
        for parent in above:
            children[parent].add(topic)

    area_of = {area: area for area in areas}
    queue = collections.deque(sorted(areas))
    while queue:
        topic = queue.popleft()
        for child in sorted(children[topic]):
            if child not in area_of:
                area_of[child] = area_of[topic]
                queue.append(child)
    return area_of


def literals(texts, language):
    return [f"{json.dumps(text, ensure_ascii=False)}@{language}" for text in texts]


def block(subject, rows):
    return f"\n{subject}\n    " + " ;\n    ".join(f"{p} {' , '.join(o)}" for p, o in rows if o) + " .\n"


def write(names, parents, kept, texts):
    areas = [topic for topic in names if ROOT in parents[topic]]
    area_of = nearest_area(areas, parents)
    kept = {t: e for t, e in kept.items() if t in area_of and t != ROOT}
    broader = {t: sorted(nearest_kept(t, parents, kept)) for t in kept}
    scheme = {a: "id:topic-" + names[a][0].replace(" ", "-") for a in areas}

    parts = [HEADER]
    created = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())
    for area in sorted(areas):
        en, ro = AREA_TITLES.get(names[area][0]) or (texts[kept[area]]["label", x][0] for x in ("en", "ro"))
        parts.append(block(scheme[area], [
            ("a", ["skos:ConceptScheme"]),
            ("dcterms:title", literals([en[0].upper() + en[1:]], "en") + literals([ro[0].upper() + ro[1:]], "ro")),
            ("dcterms:creator", ["id:vox-project"]),
            ("dcterms:created", [f'"{created}"^^xsd:dateTime']),
            # The Computer Science Ontology asks for attribution wherever it is reused.
            ("dcterms:source", ["<https://cso.kmi.open.ac.uk>"]),
            ("dcterms:license", ["<https://creativecommons.org/licenses/by/4.0/>"])]))

    for topic in sorted(kept):
        text, area = texts[kept[topic]], area_of[topic]
        en, ro = text["label", "en"][0], text["label", "ro"][0]
        # In lower case, so that a term found in a page can be matched by exact lookup.
        other_en = {n.lower() for n in names[topic] + [en]} - {en}
        other_ro = {n.lower() for n in text.get(("altLabel", "ro"), []) + [ro]} - {ro}
        top = topic == area or area not in kept and not broader[topic]
        parts.append(block(f"<{topic}>", [
            ("a", ["skos:Concept"]),
            ("skos:prefLabel", literals([en], "en") + literals([ro], "ro")),
            ("skos:altLabel", literals(sorted(other_en), "en") + literals(sorted(other_ro), "ro")),
            ("skos:definition", literals(text.get(("description", "en"), []), "en")
                                + literals(text.get(("description", "ro"), []), "ro")),
            ("skos:inScheme", [scheme[area]]),
            ("skos:topConceptOf", [scheme[area]] if top else []),
            ("skos:broader", [f"<{parent}>" for parent in broader[topic]]),
            ("skos:exactMatch", ["wd:" + kept[topic]])]))

    OUTPUT.write_text("".join(parts), encoding="utf-8", newline="\n")
    print(f"{len(kept)} concepts in {len(areas)} topics -> {OUTPUT}")


def main():
    names, parents = read_cso()
    found = entities_by_title({group[0] for group in names.values()} - {""})
    entity_of = {topic: found[group[0]] for topic, group in names.items() if group[0] in found}
    texts = read_wikidata(set(entity_of.values()))
    write(names, parents, select(names, entity_of, texts), texts)


if __name__ == "__main__":
    main()
