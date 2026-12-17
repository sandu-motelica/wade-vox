# VoX – Web Vocabulary Extractor
## Plan complet de implementare · WADe 2026–2027 · FII UAIC

**Coordonator disciplină:** prof. Sabin-Corneliu Buraga  
**Predare:** 13 ianuarie 2027, ora 22:00 (ora locală).  
**Evaluare:** joi, 14 ianuarie 2027, 13:00–14:00, C411 (intervalul tuturor echipelor VoX; maximum 10 minute/echipă, cu întrebări).  
**Plan de lucru propus:** 17 decembrie 2026 – 12 ianuarie 2027; 13 ianuarie rezervat verificării finale.

## 0. Sursele de adevăr și regulile proiectului

- [Tema oficială VoX (propunerea nr. 5)](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/projects/index.html) – pagina verificată la 17 decembrie 2026, actualizată la 7 decembrie 2026.
- [Cerințele generale, livrabilele, bonusurile și calendarul](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-projects.html).
- [Evaluare WADe](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-exam.html).
- [Calendarul oficial al prezentărilor](https://docs.google.com/spreadsheets/d/e/2PACX-1vSv2hOtqGEF4qbepzyN8kuisyDjrqdY0KAhBg3Nt5E5AyiC-2MFby1SsvM4eMbU9LmW23VgkS8-W3Yf/pubhtml?gid=83998496&hl=en&single=true) – intervalul VoX a fost observat în tabelul public.
- [Suportul complet de curs și laboratoare](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-film.html).
- [Pagina principală WADe](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/).

Proiectul este componenta S, contribuie cu 30% la formula notei și, dacă este predat, necesită S ≥ 5. Nota finală presupune și promovarea testului scris (T ≥ 5); proiectul și prezentarea tehnică P nu au reevaluare. Echipa trebuie să fie formată din 2 persoane; lucrul individual implică penalizarea precizată în regulament (2 puncte per componentă evaluată). Contribuțiile membrilor trebuie descrise real, nu inventate. Formularul de înscriere avea termenul de 2 noiembrie 2026. Nu se modifică deliverables după termenul oficial, deoarece modificările ulterioare nu sunt luate în calcul.

**Important:** regulamentul indică și detaliile discutate în primele șapte laboratoare. Acestea nu sunt integral disponibile în paginile publice; verificați cu colegul și profesorul orice cerință suplimentară. Nu există un barem public granular sau garanția unei note maxime. Planul de mai jos este o interpretare de implementare, nu o specificație suplimentară emisă de profesor.

## 1. Produsul: VoX for Learning & Research

**Scop:** transformarea paginilor web într-un vocabular personal, multilingv, legat de concepte din baze de cunoștințe și reutilizabil în documente sau proiecte de studiu.

**Public-țintă:** studenți și cercetători care citesc documentații, cursuri și articole tehnice.

**Scenariu principal:** utilizatorul deschide un articol despre Semantic Web. Din extensia Chrome extrage expresii precum „knowledge graph”, „linked data” și „interogare SPARQL”. VoX identifică limba, prezintă termenii și contextul lor, sugerează entități din Wikidata/DBpedia și permite corectarea asocierilor. Utilizatorul salvează vocabularul într-o colecție, consultă traduceri/etichete alternative, primește recomandări relevante și partajează termenii sau colecția (cu acordul său).

**Ce NU construim:** motor de căutare universal, crawler la scară mare, traducător complet, chatbot generalist, aplicație mobilă nativă, antrenare LLM, blockchain. Chrome este platforma inițială; compatibilitatea Firefox este opțională. Nu confundăm termenul textual cu entitatea semantică pe care o desemnează.

### 1.1 Funcționalități

| ID | Funcție | Condiție de acceptare propusă |
|---|---|---|
| F01 | Captură din extensie | Extrage conținutul HTML relevant din pagina activă sau selecția utilizatorului; păstrează URL, titlu, limba și contextul. |
| F02 | Import alternativ | Permite încărcarea unui fișier HTML sau lipirea fragmentului HTML în dashboard; nu este necesară accesarea automată a URL-urilor arbitrare. |
| F03 | Extracție de vocabular | Detectează termeni simpli și expresii, deduplică și ordonează relevanța; nu trimite meniuri, reclame, parole ori câmpuri de formular. |
| F04 | Multilingvism | Engleză și română funcționale; etichetele și notele sunt diferențiate pe limbă, cu diacritice păstrate; limba poate fi corectată. |
| F05 | Entity linking | Pentru un termen: căutare reală în surse externe, candidați cu sursă, URI, descriere, scor și explicație. |
| F06 | Validare/editare | Acceptă, respinge, schimbă ori elimină asocierea; permite să introduci manual un URI valid. Nu acceptă automat candidați ambigui. |
| F07 | Colecții și management | Creează, redenumește, arhivează și șterge colecții; adaugă/editează/șterge termeni, note, taguri și legături; căutare și filtre. |
| F08 | Detalii termen | Formă originală, formă normalizată, definiție (cu sursă), contexte, pagini, relații semantice, etichete multilingve, statusul asocierii. |
| F09 | Vocabular semantic | SKOS: concepte, etichete, scheme, relații broader/narrower/related; interogări reale în triple store. |
| F10 | Explorare graf | Vizualizare cu noduri pentru termeni, concepte și surse; selecția arată relațiile și contextul; listă accesibilă ca alternativă. |
| F11 | Recomandări personalizate | Recomandă termeni/concepte din colecții și subiecte, pe baza conținutului, profilului și interacțiunilor. Explică recomandările. |
| F12 | Import/export semantic | Export Turtle și JSON-LD, opțional CSV; RDF validat înainte de stocare sau export. |
| F13 | Partajare | Link HTTPS stabil pentru fiecare resursă partajabilă; HTML cu RDFa și schema.org; reprezentări RDF. QR opțional. Partajare privată implicit. |
| F14 | Interfață i18n | UI EN/RO, formatarea datelor pe locale, Unicode, etichete de limbă, fallback explicit. |
| F15 | Demo educațional | Trei scenarii end-to-end reproductibile, cu date de test licențiate și exemple reale de Linked Data. |

F01–F09, F11, F13–F15 acoperă capabilitățile centrale. F02, F10, CSV și QR sunt propuneri suplimentare, nu obligații distincte din enunț. Documentația și testele nu se amână până după implementare.

## 2. Matrice de trasabilitate: cerințele profesorului

Fiecare rând trebuie validat printr-un test și o dovadă concretă înainte de predare.

| ID | Cerință oficială (parafrazată) | Implementarea aleasă | Dovadă / criteriu de acceptare |
|---|---|---|---|
| V01 | Utilitar web/browser | Extensie Chromium Manifest V3 | Instalare locală, analiză din tabul activ |
| V02 | Vocabular din HTML | Parser HTML + NLP pe text extras | Fixture HTML; termeni corecți și sursă |
| V03 | Vocabular multilingv | EN/RO, SKOS language tags, lematizare | Același concept cu etichete în ambele limbi |
| V04 | Legarea termenilor de modele | SKOS + Wikidata/DBpedia + Schema.org | URI real, status, sursă, corectare |
| V05 | Prototip într-un domeniu | Learning & Research | Trei demo-uri din educație/cercetare |
| V06 | Internaționalizare | Interfață, text, limbă și metadate | Cazuri RO/EN; Unicode |
| G01 | Arhitectură orientată pe servicii | Core API, NLP, recommender, RDF store | Diagrame C4 + containere independente |
| G02 | Microserviciu de recomandare | Recommender dedicat, API propriu | Recomandările se schimbă la schimbarea profilului sau feedbackului |
| G03 | RDF pentru datele aplicației | Triple store ca sursă de adevăr pentru datele de domeniu | Documente, vocabular, utilizatori pseudonimi, preferințe, interacțiuni și relații materializate ca RDF |
| G04 | Interogare SPARQL | Query-uri versionate, folosite în funcțiile produsului | Demonstrație query + rezultat în UI |
| G05 | HTML valid cu Schema.org și RDFa | Pagini de resurse server-rendered, semantic adnotate | Verificare W3C + Schema Markup Validator, RDFa extras și comparat |
| G06 | Resurse accesibile prin URL/QR | URI persistente, negocierea reprezentării | URL deschis în browser și accept Turtle/JSON-LD |
| G07 | REST/GraphQL și documentare | REST, OpenAPI; exemple pentru toate fluxurile | Spec publică, validare contract și utilizare |
| G08 | Inginerie web și management cod | Teste, CI, module, issues, wiki | Build/test reproductibil, commituri reale |
| G09 | Licențe | MIT pentru cod, CC pentru date originale redistribuibile | LICENSE, data license, atribuire surse; respectarea licențelor terților |
| G10 | Evaluare și livrare | Instanță publică, documente și demo video | Linkuri accesibile, deployment verificat |
| G11 | Colaborare și contribuții | Doi membri, responsabilități și review | Wiki cu contribuții demonstrabile |

DCAT este o posibilitate sugerată în enunț pentru scenarii cu date intensive, nu o condiție generală a VoX. Putem adăuga opțional o descriere DCAT pentru catalogul vocabularelor, numai după finalizarea cerințelor obligatorii.

## 3. Stack tehnic recomandat (decizie de proiect, nu impunere WADe)

| Componentă | Alegere | Motiv |
|---|---|---|
| Extensie | TypeScript + React + Vite, Manifest V3 | UI ușor de utilizat, captură explicită prin permisiunea activeTab |
| Dashboard | React + TypeScript + Vite | Refolosire componente, testare simplă |
| Core API | ASP.NET Core Web API (versiune LTS suportată) + AngleSharp | C#, contracte REST, parsing HTML, orchestrare |
| RDF client | dotNetRDF | RDF/SPARQL și serializări |
| NLP | Python + FastAPI + spaCy, modele RO și EN | Lematizare, expresii nominale și analiza limbii |
| Recommendation API | ASP.NET Core Minimal API, separat | Demonstrează un microserviciu dedicat |
| Triple store | Apache Jena Fuseki + TDB2 | Persistență RDF, SPARQL Query/Update |
| Validare | SHACL prin bibliotecă compatibilă (dotNetRDF/Jena; alegere după spike) | Validare reală a grafului |
| Structuri semantice | SKOS, RDF/RDFS, Schema.org, Dublin Core Terms, PROV-O | Modele reutilizabile și provenance |
| Surse externe | Wikidata Search API + SPARQL; DBpedia SPARQL; Schema.org pentru tipuri | Identificare și îmbogățire verificabile |
| Infra | Docker Compose, GitHub Actions, reverse proxy Caddy/Nginx, VPS | Deployment reproductibil cu HTTPS |
| Teste | xUnit, pytest, Vitest/Playwright | Unit, integration, E2E |
| Graf | Bibliotecă client ușoară, de ex. Cytoscape.js | Vizualizarea relațiilor din RDF |

La inițializare, Claude Code verifică versiunile oficiale curente, compatibilitatea modelelor NLP, API-urilor RDF/SHACL și licențele, apoi fixează dependențele și imaginile Docker. Nu se bazează pe versiuni presupuse. Dacă implementarea SHACL în C# este problematică, se poate rula validarea cu pySHACL în serviciul Python sau Jena SHACL, păstrând aceeași arhitectură și aceleași teste.

### 3.1 Arhitectură

```mermaid
flowchart LR
  Ext[Chrome extension] -->|HTTPS REST| Core[ASP.NET Core API]
  UI[React Dashboard] -->|HTTPS REST| Core
  Core -->|HTML blocks / JSON| NLP[Python NLP service]
  Core -->|candidate lookup| KB[Wikidata / DBpedia]
  Core -->|SPARQL query and update| RDF[(Fuseki RDF store)]
  Core -->|REST| Rec[Recommendation microservice]
  Rec -->|Read-only SPARQL| RDF
  Core -->|RDFa HTML / Turtle / JSON-LD| Public[Public resource pages]
```

**Fluxul principal:** captură voluntară → curățare HTML → NLP → candidați → confirmare → RDF valid → persistare → interogare → recomandări → partajare. Serviciile interne și interfața Fuseki nu sunt expuse public direct. Core rămâne singurul writer al grafului; recommender-ul are numai citire. NLP are răspuns determinist pe input, nu gestionează utilizatori și nu scrie în storage. Monorepo, fără Kubernetes sau broker de mesaje.

### 3.2 Structura repository-ului propusă

```text
vox/
  CLAUDE.md
  README.md
  LICENSE
  DATA-LICENSE.md
  THIRD-PARTY-NOTICES.md
  .env.example
  docker-compose.yml
  .github/workflows/ci.yml
  apps/
    extension/
    web/
  services/
    core-api/
    nlp-service/
    recommendation-api/
  semantic/
    ontology/             # vocabularul propriu minimal
    shapes/               # SHACL
    queries/              # SPARQL cu exemple
    seed/                 # date de demo + licență
    rules/                # inferențe
  contracts/
    openapi.yaml
  infra/
    fuseki/
    proxy/
  docs/
    architecture/
    report/index.html
    user-guide/index.html
    requirements-matrix.md
    demo-script.md
    test-evidence/
  tests/
    fixtures/
    integration/
    e2e/
```

Wiki public în engleză: Home, Requirements, Architecture, Implementation Progress, Team Contributions, API, Semantic Model, Technical Report, User Guide, Deployment, Demonstration, Testing. Etichete minime ale proiectului: `project`, `infoiasi`, `wade`, `web`. În GitHub, pune-le și la repository topics și include indexarea lor în wiki. Toate livrabilele trebuie legate acolo. GitHub Issues pentru taskuri; nu fabrica commituri sau muncă a colegului.

## 4. Modelul semantic: partea esențială

### 4.1 Modele reutilizate

| Entitate | Model |
|---|---|
| Pagină capturată | schema:WebPage, dcterms:source, dcterms:language |
| Colecție | skos:ConceptScheme, dcterms:title, dcterms:created |
| Concept din vocabularul utilizatorului | skos:Concept, skos:prefLabel, skos:altLabel, skos:definition |
| TermOccurrence | vox:TermOccurrence – formă textuală, limbă, citat scurt, poziție, pagină |
| Mapping | vox:ConceptMapping – sursă, țintă, scor, metodă, status, proveniență |
| Relații | skos:broader, skos:narrower, skos:related, skos:exactMatch, skos:closeMatch |
| Profil / preferință | schema:Person (pseudonim), vox:TopicPreference |
| Interacțiune | vox:Interaction; acțiune, resursă, moment, pseudonim |
| Proveniență | prov:wasDerivedFrom, prov:generatedAtTime |
| Catalog (opțional) | dcat:Catalog / dcat:Dataset |

Un termen ambiguu nu este automat echivalent cu un concept extern. `skos:exactMatch` doar pentru mapări confirmate cu aceeași semnificație; altfel `skos:closeMatch` ori candidat nematerializat ca relație SKOS până la confirmare. `owl:sameAs` nu este folosit pentru simple sinonime. Fiecare sursă are URI și licență. Datele private stau în grafuri separate pe utilizatori sau colecții, cu autorizare aplicată înaintea fiecărei operații.

### 4.2 Exemplu Turtle (ilustrativ, identificatorii locali nu pretind a fi resurse deja publicate)

```turtle
@prefix vox: <https://example.org/vox/vocab#> .
@prefix id: <https://example.org/vox/id/> .
@prefix skos: <http://www.w3.org/2004/02/skos/core#> .
@prefix schema: <https://schema.org/> .
@prefix dcterms: <http://purl.org/dc/terms/> .
@prefix prov: <http://www.w3.org/ns/prov#> .

id:semantic-web a skos:Concept ;
  skos:prefLabel "Semantic Web"@en ;
  skos:prefLabel "Web semantic"@ro ;
  skos:inScheme id:web-knowledge ;
  skos:related id:linked-data .

id:web-knowledge a skos:ConceptScheme ;
  dcterms:title "Web Knowledge"@en .

id:source-1 a schema:WebPage ;
  schema:url <https://www.w3.org/TR/rdf-primer/> .

id:occurrence-1 a vox:TermOccurrence ;
  vox:denotes id:semantic-web ;
  vox:surfaceForm "Semantic Web"@en ;
  prov:wasDerivedFrom id:source-1 .
```

În producție, înlocuim example.org cu domeniul propriu configurabil, stabil. RDF-ul trebuie să fie corect sintactic și semantic. Păstrăm datele aplicației în RDF, inclusiv preferințe, comportament și colecții; parole/secrete/tokenuri și cache-uri tehnice nu se expun ca resurse publice. Dacă folosim un identity provider sau un store tehnic pentru credențiale, explicăm separarea de modelul RDF al domeniului, fără a muta datele aplicației în SQL.

### 4.3 Interogările SPARQL (minim 8, țintă internă)

1. Termeni dintr-o colecție, cu eticheta în limba utilizatorului și fallback.
2. Sursele și ocurențele unui concept, cu data capturării.
3. Concepte fără mapare acceptată.
4. Cele mai frecvente concepte din documente distincte (GROUP BY și COUNT).
5. Vecini semantici, inclusiv strămoși prin property paths.
6. Alte concepte relevante din colecții comune.
7. Termeni recomandați pe baza preferințelor și a feedbackului real.
8. Concepte cu etichete în ambele limbi, lipsuri de traducere.
9. Concepte reținute dintr-o sursă externă și proveniența lor.
10. Export CONSTRUCT al vocabularelor partajate.

Exemplu de query pentru conceptele dintr-o schemă; URI-ul se furnizează parametrizat, iar graful se selectează pe server după autorizare:

```sparql
PREFIX skos: <http://www.w3.org/2004/02/skos/core#>
SELECT ?concept ?label (COUNT(DISTINCT ?occ) AS ?mentions)
WHERE {
  ?concept a skos:Concept ;
           skos:inScheme <https://example.org/vox/id/web-knowledge> ;
           skos:prefLabel ?label .
  FILTER(LANGMATCHES(LANG(?label), "en"))
  OPTIONAL {
    ?occ <https://example.org/vox/vocab#denotes> ?concept .
  }
}
GROUP BY ?concept ?label
ORDER BY DESC(?mentions)
```

Query-urile se află în `semantic/queries`, au scop, test și eșantion de rezultate. Nu se concatenează input arbitrar în SPARQL. Interogările și autorizarea se testează inclusiv cu input malițios.

### 4.4 SHACL și inferențe

- Shapes: concept cu etichetă și colecție, maximum o prefLabel pentru fiecare limbă, ocurență cu pagină + formă originală, mapare cu țintă IRI/status/scor, interacțiune cu tip și resursă.
- Verificăm intervalul scorului [0,1], valorile limbi/status și referințe. Validarea blochează commitul invalid și întoarce mesaje utile.
- Reguli simple demonstrabile: `broader` inversează `narrower`; relații broaderTransitive pentru strămoși; concepte legate prin taguri/subiecte comune. Folosim fie inferențele Jena, fie reguli explicite materializate (documentăm exact mecanismul).
- Raportăm exemple „before/after reasoning”, fără a susține implementarea OWL DL completă dacă folosim doar un subset de reguli.

## 5. Motorul de extracție și asociere semantică

### 5.1 Pipeline NLP

1. Extensia citește DOM-ul paginii active după click; preferă `article/main` sau selecție, elimină scripturi, formulare, meniuri și conținut ascuns. Trimite fragmentul minim necesar.
2. API parsează HTML inert cu AngleSharp, limitează dimensiunea, păstrează titlul, limba și paragrafele.
3. NLP detectează limba din HTML și text, permite override. Pentru EN/RO folosește modele spaCy compatibile. Pentru pagini mixte detectează per bloc când este fezabil; limbi nesuportate sunt marcate explicit.
4. Candidate generation: substantive, expresii nominale, entități, n-grams cu filtrare; păstrează forma originală și lemmele unde modelul le oferă.
5. Curățare: stopwords pe limbă, normalizează Unicode, elimină fragmente triviale, deduplică fără a pierde sensuri distincte, păstrează diacriticele.
6. Rank: frecvență normalizată, relevanță în titlu/headings, lungime, distribuție în paragrafe; opțional TF-IDF pe corpus demo. Returnează top 30–50, cu contexte scurte și scoruri explicate.
7. Utilizatorul revizuiește, schimbă limba, acceptă/rejectează și adaugă termeni manual.
8. Persistă numai selecția aprobată, metadate și context minim. Nu republica integral conținutul paginii originale.

### 5.2 Entity linking

- Adapter Wikidata: căutare etichete/aliasuri în limba termenului; obține QID, descrieri, tipuri, URL și etichete EN/RO existente.
- Adapter DBpedia: lookup/SPARQL după etichete și limbă, returnează URI reale și tipuri; tratează distinct indisponibilitatea sau lipsa datelor.
- Vocabular SKOS local pentru termenii din domeniul ales; Schema.org descrie resursele și poate constitui o a treia sursă de concepte/tipuri atunci când termenul chiar corespunde.
- Scor propus: 45% asemănare lexicală, 30% potrivire cu contextul/descrierea, 15% potrivire de tip/domeniu, 10% semnale din limba termenului. Componentele se normalizează; lipsa semnalelor trebuie tratată explicit.
- Afișează top 3–5 candidați, motivul și sursa. Pragurile sunt calibrate pe setul manual de validare; când avem candidați apropiați, cerem confirmare. Niciun QID, URI, citat sau definiție nu se inventează. Maparea manuală rămâne mereu disponibilă.
- Cache cu TTL, timeout, retry limitat și rate limiting pentru serviciile externe. Dacă acestea nu răspund, permite analiză locală și mapare manuală, iar UI arată eroarea. Demo-ul offline are fixture/cache marcat, nu date live simulate.
- Traduce etichetele prin datele externe dacă există; nu prezintă o etichetă tradusă automat drept informație confirmată din Wikidata.

## 6. Microserviciul de recomandări (obligatoriu separat)

**Nu este același lucru cu entity linking.** Prima operație dezambiguizează un termen. Recommender-ul sugerează concepte sau resurse noi utilizatorului.

- Candidate set: concepte din colecțiile autorizate, taxonomia publică, resursele de învățare și vecinii semantici ai conceptelor salvate.
- Conținut: potrivire de taguri, Jaccard/cosine, relații SKOS, proximitate de subiect.
- Profil: domenii preferate, limba, interese declarate și concepte deja studiate.
- Comportament: deschidere detalii, salvare, acceptare mapare, like, dismiss; ponderi cu decay temporal.
- Scor inițial propus: `0.50 * content + 0.30 * profile + 0.20 * behavior`. Toate componentele sunt în [0,1]; ponderi renormalizate când un semnal lipsește. Degradare pentru respingeri, excludere duplicate; cold start din topicurile alese și relevanța conținutului.
- Răspuns: concept URI, etichetă, scor, explicație și semnale distincte. Datele sunt interogate din RDF, nu generate aleatoriu.
- Test demonstrabil: același set de candidați, două profiluri diferite; apoi modificarea preferințelor sau feedbackului schimbă ordinea. Arată query, scor și schimbarea în interfață.
- Referința cerută de profesor: [A Personalized Tag-Based Recommendation in Social Web Systems](https://arxiv.org/abs/1203.0332). Explică în raport cum adaptăm principiul tag-based la vocabular; nu pretindem reproducerea algoritmului articolului dacă folosim ponderarea proprie.

## 7. API și frontend

### 7.1 Contract API propus

| Metodă | Rută | Rol |
|---|---|---|
| POST | /api/v1/extractions | Trimite HTML, URL, limbă și primește termeni candidați |
| GET | /api/v1/extractions/{id} | Rezultatul analizei, status și avertismente |
| GET/POST | /api/v1/collections | Listare și creare colecții |
| GET/PATCH/DELETE | /api/v1/collections/{id} | Detalii/editare/ștergere |
| GET/POST | /api/v1/collections/{id}/terms | Listare și salvare termeni |
| GET/PATCH/DELETE | /api/v1/terms/{id} | Detalii, editare, eliminare |
| GET | /api/v1/terms/{id}/candidates | Candidați semantici |
| PUT | /api/v1/terms/{id}/mapping | Alegere/confirmare manuală |
| GET | /api/v1/collections/{id}/graph | Noduri și muchii din RDF |
| GET | /api/v1/recommendations | Recomandări personalizate |
| PUT | /api/v1/profile/preferences | Preferințe de subiect și limbă |
| POST | /api/v1/interactions | Feedback real |
| GET | /api/v1/collections/{id}/export?format=turtle | Reprezentare RDF, alternativ JSON-LD |
| PUT | /api/v1/resources/{id}/visibility | Activare/revocare partajare |
| GET | /id/{type}/{id} | HTML/RDFa sau RDF prin negociere HTTP |
| GET | /health | Starea serviciilor |
| GET | /openapi.json | Contract OpenAPI |

Recommendation API intern: POST /internal/v1/recommendations (identitate pseudonimă autorizată, filtre, context) → listă de resurse cu scor și explicații. NLP intern: POST /internal/v1/extract. API-urile interne sunt protejate; contracte și exemple pentru erori, inclusiv 400/401/403/404/413/422/429/503. Spec și implementarea se compară automat.

### 7.2 Ecrane necesare

**Extensie:** popup cu pagina/limba detectată, buton Analyze, progres real, lista termenilor, selecție și salvare, link către dashboard, erori inteligibile, captură din selecție. Permisiuni minime, fără citirea automată a istoricului sau a paginilor nesolicitate.

**Dashboard:**
- Overview: colecții recente, termeni, sugestii.
- Analyze: import HTML, preview, rezultat și revizuire termeni.
- Collections: CRUD, căutare, sortare, filtre, export.
- Term Detail: etichete, surse și contexte, mapping editor cu compararea candidaților.
- Semantic Graph: vecini, relații și filtru.
- Recommendations: explicații, save/dismiss, actualizare scor.
- Profile: limbă și interese.
- Resource Share: publica/revocă linkul; pagină semantică HTML validă.

Paginile publice sunt randate server-side cu RDFa și Schema.org; validarea HTML și a RDFa este independentă de UI React. Pentru RDF se respectă Accept header, Content-Type și identificatori stabili. Nu publicăm date private, evenimente de tracking ori fragmente private.

### 7.3 Nefuncționale

- UX: responsive, tastatură, contrast, stări loading/empty/error, accesibilitate, localizare RO/EN.
- Autorizare per owner, autentificare demo funcțională, tokenuri scurte și secrete numai în configurația serverului; niciun secret în repository sau client.
- HTML neîncrezător: parsează inert, sanitizează outputul împotriva XSS, respinge fișiere prea mari, nu executa scripturi.
- Fără fetch arbitrar de URL pe server în MVP (evită SSRF); dacă se introduce, necesită restricții IP/redirect și testare.
- Rate limits, timeout-uri, jurnal tehnic fără text sensibil, CSP/CORS restrictive, HTTPS, backup RDF persistent și procedură restore.
- Interoperabilitate: serializări standard, URI rezolvabile, vocabular propriu documentat. Nu expunem Fuseki Update.
- Performanță: măsoară latența de parsare/NLP/lookup separat; ținte orientative pentru documente de până la 50 KB: extracție locală sub 3 secunde și lookup progresiv; raportăm măsurători reale, nu valori inventate.

## 8. Testare și criterii de acceptare

### Test suite minimă (propunere)

| Arie | Verificări |
|---|---|
| HTML | articol, selecție, pagină cu menu/script/form, HTML invalid, document gol, Unicode, upload mare |
| NLP | EN, RO, pagină mixtă, expresii precum "knowledge graph", diacritice, duplicare, input nesuportat |
| Linking | termeni ambigui, lipsa candidaților, două surse, alegere manuală, timeout, interogare externă cu dovezi |
| RDF | serializare round-trip, persistență după restart, SHACL valid/invalid, language-tags |
| SPARQL | 8+ query-uri concrete cu rezultate așteptate; scoping per utilizator |
| Recomandări | cold start, schimbare preferințe, feedback, scor reproductibil |
| API | contract OpenAPI, erori, Unauthorized, Forbidden, validarea payloadurilor |
| UI/extension | click-capture-review-save-edit-share, navigare, localizare, erori și privacy |
| Linked Data | URL stabil, RDFa extras, negociere JSON-LD/Turtle, 404/403 pentru resurse neverificate sau private |
| Deployment | build de la zero, servicii health, persistență/backup restore, HTTPS, E2E de pe instanța publică |

**Evaluare empirică:** construim un mic set de referință manual, minimum 12 documente (6 RO, 6 EN, ideal 20–30 total) și aproximativ 100 termeni adnotați. Măsurăm precision/recall/F1 pentru extracție, top-1/top-3 accuracy pentru mapping, acoperire, latență și cazuri ambigue. Definim unitatea de comparație (termen normalizat, limbă, sens) înainte de evaluare. Dacă setul este mic, îl declarăm ca pilot, nu generalizăm. Nu fabricăm rezultate sau benchmarkuri. Evaluarea recommender-ului include cazuri funcționale, nu pretinde validare pe utilizatori reali în absența datelor.

**Gate de final:** toate G/V din matrice au status DONE cu test/verificare, cele trei studii de caz funcționează, nu există defecte blocante, documentația și UI reflectă implementarea, sursele sunt atribuite, instanța publicată verificată. Bonusurile nu trebuie să pună în pericol cerințele de bază.

## 9. Bonusuri și strategie de punctaj

Regulamentul enumeră un plafon total de 3 puncte bonus, fără distribuție garantată între criterii. Bonusurile presupun proiect complet și operațional.

| Opțiune din regulament | Plan |
|---|---|
| SHACL | DA: shapes, validare pe write, invalid fixture, raport |
| Solid | Opțional: omit în prima versiune; descentralizarea este costisitoare |
| Deep/Machine Learning sau blockchain | DA, modest: NLP prin modele preantrenate; documentăm exact. Nu presupunem automat că utilizarea unei biblioteci asigură bonusul |
| UX / paradigme de interacțiune | DA: compare candidates, feedback, accesibilitate, explicare recomandări |
| Reasoning | DA: reguli SKOS/RDFS și demonstrarea inferențelor Jena ori reguli explicite |
| Interoperabilitate, performanță, securitate | DA: negociere formate, validatori, teste, măsurători, threat model |

Alți factori de evaluare: creativitate, impact/utilitate, maturitatea produsului, cloud, colaborare, ergonomie și substanță tehnică. Demonstrează beneficiul utilizatorului prin scenarii, nu doar prin lista tehnologiilor. Contribuțiile ambilor membri trebuie reflectate în wiki.

## 10. Livrabile și documentație

1. **Wiki public în engleză și repository:** progres real, contribuții, tags, linkuri către fiecare livrabil, instalare locală și deployment.
2. **Arhitectură software:** C4 Context, Container și Component (cel puțin componentele relevante); sequence diagrams pentru captura HTML, mapping și recomandări; formate de intrare/ieșire, model RDF, fluxurile și design-ul de interfață.
3. **OpenAPI:** contract oficial al proiectului VoX, exemple request/response, authentication, status codes și 3 fluxuri end-to-end.
4. **Technical report:** Scholarly HTML în engleză, echivalentul a cel puțin 10 pagini A4. Secțiuni:
   - abstract, problem statement, obiective, use cases;
   - arhitectură/decizii/trade-offs;
   - structuri de date, schema SKOS/RDF, exemplu Turtle, SHACL;
   - procesarea HTML/NLP și entity linking;
   - API REST, exemple și modele de răspuns;
   - integrare Wikidata/DBpedia, provenance și limite;
   - interogări SPARQL și explicații;
   - Linked Data, schema.org și RDFa, negocierea formatelor;
   - recommender (metodă, algoritm, feedback), reasoning;
   - securitate, performanță, testare, măsurători reale;
   - concluzii/limite/future work, bibliografie și contribuții.
   
   Folosiți CSS print și verificați prin export de probă că raportul chiar atinge echivalentul cerut; nu umpleți pagini artificial.
5. **User guide:** Scholarly HTML, capturi ale aplicației reale, instalarea extensiei, autentificare/demo, pași expliciți și cel puțin 3 studii de caz.
6. **Video demo HD/UHD, 5–7 minute:** problemă (30s), extensie (60s), gestionare/mapping (60s), RDF/SPARQL (60s), recommender (60s), resurse/SHACL/reasoning (60s), concluzie (30s). Înregistrați după release candidate.
7. **Aplicație publicată și complet funcțională:** dashboard + API + documentație + link de instalare/ZIP verificat al extensiei. Nu este necesară publicarea în Chrome Web Store din enunț; instrucțiunile Load unpacked trebuie să funcționeze. Includeți commit SHA/release fixat și cont demo fără date personale.

### Trei studii de caz pentru ghid, video și test E2E

- **Research:** articol/documentație în engleză despre RDF, extragere, entity linking, relații, export.
- **Educație RO/EN:** două documente despre același subiect; leagă etichete românești și englezești de același concept confirmat, păstrează sursele.
- **Personalizare:** doi utilizatori cu interese diferite explorează vocabularul, primesc recomandări diferite, dau feedback; query SPARQL, distribuire consensuală a unei colecții demo prin URL și verificare RDFa.

Pentru prezentarea live de maximum 10 minute, țintiți o demonstrație de 7–8 minute și lăsați 2–3 minute întrebărilor. Accent pe RDF, SPARQL, entity linking și microserviciul de recomandări, nu doar pe design.

## 11. Backlog și calendar concret

| Etapă | Date | Taskuri și rezultat |
|---|---|---|
| P0 – contractul de proiect | 17–18 dec | Citește cerințele, confirmă cerințele din laborator și echipa, definește exemple RO/EN și matricea, configurează repo/wiki/CLAUDE.md. |
| P1 – spike semantic | 19–20 dec | Docker Compose + Fuseki persistent, ontologie SKOS, seed în Turtle, dotNetRDF, 3 query-uri, validare SHACL, endpoint REST; verifică lookup Wikidata/DBpedia și modele spaCy. Gate: RDF scris și citit real. |
| P2 – captura și NLP | 21–23 dec | Parser HTML, extensie MV3, endpoint extraction, pipeline RO/EN, fixtures, primele evaluări. Gate: extrage dintr-o pagină reală și din HTML local. |
| P3 – management și linking | 24–28 dec | CRUD colecții/concepte/ocurențe, candidate ranking, acceptare/respingere, proveniență, căutare și filtre. Program flexibil de sărbători; dacă nu lucrezi, mută acest interval în buffer, nu elimina testele. Gate: concept salvat în RDF și mapare corectabilă. |
| P4 – recomandări | 29–30 dec | Serviciu separat, query-uri profil/conținut/feedback, scoring, cold start, explicații și UI. Gate: test reproducibil de personalizare. |
| P5 – Linked Data și bonusuri | 31 dec–3 ian | Pagini RDFa/Schema.org, URI, export, SHACL complet, reguli și graf. Gate: validatori și query-uri demonstrate. |
| P6 – integrare | 4–6 ian | Security, E2E, benchmark manual, UX/i18n, CI, bug fixing. Gate: matrice de trasabilitate verificată cu dovezi. |
| P7 – deployment | 7–8 ian | VPS, SSL, configurare, volum persistent, backup/restore, test de pe browser curat, release candidate. |
| P8 – documentare și video | 9–11 ian | Finalizează raportul, ghidul și capturile; video 5–7 min, wiki, contribuții, release. Documentele au drafturi progresive încă din P0. |
| P9 – freeze | 12 ian | Repetiție, revizuire de către coleg, verificare linkuri, tag release, checklist, fixuri finale. |
| Buffer | 13 ian | Ultima verificare/predare înainte de ora 22:00. Nu modifica resursele după deadline. |
| Prezentare | 14 ian | 13:00–14:00, C411; maximum 10 minute/echipă. |

**Împărțire posibilă, de confirmat cu colegul:** membrul A – RDF, Core API, linking, deployment și raport semantic; membrul B – extensie, NLP/dashboard, testare și ghid; recomandați să împărțiți și implementarea recommendation service, iar ambii să facă review și prezentare. Dacă planul dvs. real diferă, actualizați-l în wiki; nu atribuiți artificial munca.

## 12. Workflow Claude Code — instrucțiuni gata de folosit

Copiază acest document în rădăcina repository-ului ca plan de lucru. Creează un `CLAUDE.md` scurt care îl referă, nu începe cu promptul „implementează tot”.

```text
You are a senior software engineer implementing VoX (Web Vocabulary Extractor)
for the WADe course at UAIC. Read VoX_Implementation_Plan.md and the official
WADe source pages linked in section 0 before coding.

The requirements matrix V01–V06/G01–G11 is binding. Product/stack choices and
numeric targets are proposals, not professor requirements. Ask before changing
mandatory scope, architecture or the selected education/research domain.

Work one phase at a time. First inspect the repository and official documents.
Produce a phase plan with files, contracts, acceptance criteria, tests, and
risks. Implement only the requested phase. Use supported, compatible versions
and pin them. Use clean modular C#/TypeScript/Python, not over-engineering.

RDF is the domain source of truth, and SPARQL must drive actual features.
Recommendations must be an independent functional microservice using content,
preferences and behavior. Never fabricate external entities, benchmark data,
test results, contributors, commit history, or sources. Do not copy entire
copyrighted webpages or disclose secrets.

For every phase:
1. Implement genuine functionality and update docs/requirements-matrix.md.
2. Write tests and run them, including integration tests where applicable.
3. Record commands/results and cite source files; report unresolved failures.
4. Update English wiki-ready progress notes and OpenAPI/diagrams as needed.
5. Stop at the phase gate and summarize DONE / PARTIAL / NOT DONE items.
Do not declare a requirement complete without visible evidence.
Begin with P0 and P1 only. Before P2, present the actual spike results for review.
```

**Comenzi de control propuse:** `docker compose up --build`, `dotnet test`, `pytest`, `npm run test`, `npm run build`, suite E2E cu Playwright. După setup, documentează comenzile exacte din repo (nu declara că există înainte de implementare). După fiecare etapă, cere un review al diferențelor, testelor și matricei de cerințe. Abia apoi aprobă etapa următoare. Nu accepta mock-uri în fluxurile finale; fixtures pot fi utilizate doar în teste ori demo explicit etichetat.

## 13. Linkuri oferite de profesor – inventar de studiu

Aceste linkuri sunt extrase din paginile oficiale VoX, WADe Projects și syllabus. Am inclus toate referințele tehnice și administrative direct relevante de pe pagina temei și a cerințelor, plus o selecție a cursurilor/laboratoarelor care susțin implementarea. Nu includ resursele dedicate exclusiv altor proiecte. Accesibilitatea fiecărui site extern nu este garantată; legăturile marcate „acces neconfirmat” sunt listate de profesor, dar nu au putut fi deschise prin căutare.

### A. Linkurile temei VoX

- [MDN – Build a cross-browser extension](https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/Build_a_cross_browser_extension)
- [Schema.org](https://schema.org/)
- [DBpedia – SPARQL](https://www.dbpedia.org/resources/sparql/)
- [Wikidata – SPARQL Query Help](https://www.wikidata.org/wiki/Wikidata:SPARQL_query_service/Wikidata_Query_Help)
- [W3C – Data Catalog Vocabulary (DCAT) v3](https://www.w3.org/TR/vocab-dcat-3/)
- [W3C – Internationalization](https://www.w3.org/International/)
- [Formular înscriere/evaluare proiect](https://docs.google.com/forms/d/e/1FAIpQLScyGRByblhxwtv23AA50uA-Upu0MYfX034YVPVsWG2vRUuitQ/viewform) (termen expirat; formular închis).
- [Statistica proiectelor înscrise](https://docs.google.com/spreadsheets/d/e/2PACX-1vSv2hOtqGEF4qbepzyN8kuisyDjrqdY0KAhBg3Nt5E5AyiC-2MFby1SsvM4eMbU9LmW23VgkS8-W3Yf/pubhtml?gid=381800603&hl=en&single=true)

### B. Linkurile din pagina de requirements & deliverables

**Recomandări, semantică și validare**
- [A Personalized Tag-Based Recommendation in Social Web Systems](https://arxiv.org/abs/1203.0332)
- [W3C Markup Validation Service](https://validator.w3.org/)
- [Wikidata](https://www.wikidata.org/)
- [DBpedia](https://www.dbpedia.org/about/)
- RDF, Schema.org, RDFa, knowledge models, Linked Data și SHACL: [syllabus WADe](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-film.html); vezi săptămânile 5–7, 9 și 11–13 și materialele directe mai jos.

**Software engineering, arhitectură și UI**
- [GitHub Student Developer Pack](https://education.github.com/pack)
- [CNCF Landscape](https://landscape.cncf.io/)
- [Software Quality Checklist](https://technical-reference.readthedocs.io/en/latest/quality/software-checklist.html)
- [Web Developer Checklist – Toptal](https://www.toptal.com/developers/webdevchecklist)
- [Front-End Checklist](https://frontendchecklist.io/)
- [Things end users care about but programmers don't](https://instadeq.com/blog/posts/things-end-users-care-about-but-programmers-dont/)
- [Awesome Falsehood](https://github.com/kdeldycke/awesome-falsehood)
- [UI Faces](https://uifaces.co/)
- [C4 Model](https://c4model.com/)
- [Design Docs / RFCs – Pragmatic Engineer](https://blog.pragmaticengineer.com/rfcs-and-design-docs/)
- [OpenAPI Specification](https://github.com/OAI/OpenAPI-Specification)
- [Free for developers](https://free-for.dev/)
- [Mockaroo](https://www.mockaroo.com/)

**Documentație, licențiere și prezentare**
- [Awesome README Template](https://github.com/Louis3797/awesome-readme-template)
- [Technical Writing](https://mcmassociates.io/textbook/english/index_english.html) (acces neconfirmat)
- [Scholarly HTML](https://w3c.github.io/scholarly-html/)
- [Open Source Initiative – Licenses](https://opensource.org/licenses)
- [Creative Commons Licenses](https://creativecommons.org/cc-licenses/)
- [TLDRLegal](https://www.tldrlegal.com/)
- [Social Coding and Open Software](https://coderefinery.github.io/social-coding/)
- [Awesome Speaking](https://github.com/matteofigus/awesome-speaking)

**Bonusuri**
- [Solid Project](https://solidproject.org/)
- [HermiT](https://www.hermit-reasoner.com/) (acces neconfirmat)
- [Pellet reasoner](https://github.com/stardog-union/pellet)
- [RDFox reasoning](https://docs.oxfordsemantic.tech/reasoning.html)
- [OWL implementations (W3C)](https://www.w3.org/2001/sw/wiki/OWL/Implementations)
- [Apache Jena – inference and rules](https://jena.apache.org/documentation/inference/)

### C. Materialele de curs/laborator ale profesorului care trebuie studiate pentru VoX

1. [Service-based Web Application Development. REST](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web02ServiciiWeb-REST-API.pdf)
2. [Web Application Development: Architectural Aspects](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web03DezvoltareaAplicatiilorWeb-Servicii-API-Mashup-Arhitectura.pdf) (acces neconfirmat)
3. [Aspects regarding Data and Knowledge Modeling](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web04ModelareaCunostintelor.pdf)
4. [Data Modeling in RDF](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web05ModelulRDF.pdf)
5. [Tutorial Schema.org HTML Microdata](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web-Microformats-HTML5schema.pdf) (acces neconfirmat)
6. [RDF Data Management. Accessing RDF Data via SPARQL](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web06ManagementulDatelorRDF-SPARQL.pdf)
7. [Tutorial Data Modeling in HTML: RDFa](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web-RDFa-TripleRDFinHTML.pdf)
8. [Architecture of RDF-based Applications. Linked Data](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web07ArhitecturaAplicatiilorRDF-LinkedData.pdf)
9. [Modeling Vocabularies, Taxonomies, and Thesauri with RDF Schema and SKOS](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/presentations/web08Taxonomie-RDFSchema-Lexicon-SKOS.pdf)
10. Săptămânile 12–13 – OWL, description logics și reasoning: [syllabus WADe](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-film.html), unde se află și arhivele demonstrative RDF/SPARQL/SHACL/SKOS.

### D. Instrumente și referințe din syllabus relevante pentru implementarea noastră

- [RDF 1.1 Primer](https://www.w3.org/TR/rdf-primer/)
- [JSON-LD](https://json-ld.org/)
- [Schema.org Getting Started](https://schema.org/docs/gs.html)
- [Schema Markup Validator](https://validator.schema.org/)
- [Validating RDF](https://www.validatingrdf.com/)
- [Apache Jena](https://jena.apache.org/)
- [dotNetRDF](https://dotnetrdf.org/)
- [RDF JavaScript Libraries](https://rdf.js.org/)
- [SPARQL (Wikibooks)](https://en.wikibooks.org/wiki/SPARQL)
- [Wikidata query examples](https://www.wikidata.org/wiki/Wikidata:SPARQL_query_service/queries/examples)
- [SHACL Playground](https://shacl.org/playground/)
- [SHACL Play!](https://shacl-play.sparna.fr/play/)
- [Yasgui](https://yasgui.triply.cc/)
- Mai multe exemple, tool-uri și resurse: [syllabus WADe integral](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-film.html).

### E. Referințe tehnice suplimentare de consultat în implementare (recomandările planului, nu linkuri impuse de profesor)

- [W3C SKOS Reference](https://www.w3.org/TR/skos-reference/)
- [W3C SHACL](https://www.w3.org/TR/shacl/)
- [W3C SPARQL 1.1 Query](https://www.w3.org/TR/sparql11-query/)
- [W3C PROV-O](https://www.w3.org/TR/prov-o/)
- [W3C Linked Data principles](https://www.w3.org/DesignIssues/LinkedData.html)
- [Chrome Extensions documentation](https://developer.chrome.com/docs/extensions/)
- [ASP.NET Core documentation](https://learn.microsoft.com/aspnet/core/)
- [spaCy documentation](https://spacy.io/usage)
- [Apache Jena Fuseki](https://jena.apache.org/documentation/fuseki2/)

## 14. Definition of Done finală

- [ ] Toate V01–V06/G01–G11 verificate individual și documentate.
- [ ] Extensie instalabilă, flux complet din HTML EN și RO, mapare verificată.
- [ ] RDF persistent, nu doar export; SPARQL efectiv în fluxuri.
- [ ] Microserviciu distinct de recomandare, personalizare demonstrabilă.
- [ ] HTML valid, RDFa și Schema.org, URI HTTPS și export.
- [ ] 3 studii de caz reale, rezultate și limite raportate.
- [ ] SHACL și inferențe verificate, dacă sunt revendicate ca bonus.
- [ ] Licențe și surse, date personale protejate, code review și teste.
- [ ] OpenAPI, diagrame, raport Scholarly HTML minim 10 pagini A4 echivalente.
- [ ] User guide Scholarly HTML + capturi; video HD/UHD 5–7 minute.
- [ ] Wiki public în engleză, tags, contribuții reale, linkuri către toate livrabilele.
- [ ] Deployment public verificat și release stabil înainte de 13 ianuarie, 22:00.
- [ ] Prezentare repetată, demonstrabilă în maximum 10 minute cu întrebări.

**Primul pas practic:** deschide un repo VoX, adaugă acest plan, CLAUDE.md și matricea inițială. Cere Claude Code să execute doar P0 și P1. Verifică manual că datele trec prin RDF, că SPARQL returnează rezultate și că sursele externe pot fi accesate înainte de construirea extensiei și dashboardului complet.
