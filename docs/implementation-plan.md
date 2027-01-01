# calm-news: implementační plán

Stav: návrh k odsouhlasení · 2027-01-01

## 1. Cíl

Zpravodajský přehled bez senzací. Aplikace průběžně stahuje RSS významných (primárně českých) médií, každý článek jednou ohodnotí, spojí články o stejné události, důležité události nechá ověřit silnějším modelem s vyhledáváním na webu a výsledek předloží jako krátký věcný přehled.

Úspěch znamená:

- Denní přehled má 5–10 událostí a jeho přečtení zabere do 5 minut.
- Žádná událost se v přehledu neopakuje.
- U každé události je vidět, kolik zdrojů ji potvrzuje a co je jen tvrzení.
- Provoz běží týden bez ručního zásahu.

Mimo rozsah první verze: nativní mobilní aplikace, komentáře, vlastní redakční obsah, archiv starší než retence, plné texty článků v UI.

## 2. Rozhodnutí

| # | Rozhodnutí | Důvod |
|---|---|---|
| R1 | Jádrem je vlastní backend s databází, ne task v Claudovi ani samotný MCP server. | Jen backend umí periodický sběr, stav pro deduplikaci, hodnocení každého článku právě jednou a sdílení mezi lidmi. |
| R2 | Jednotkou zobrazení je **událost** (cluster článků), ne článek. | Deduplikace je pak vlastnost datového modelu, ne filtr navíc. Počet zdrojů události je zadarmo signál významnosti. |
| R3 | Triáž ukládá **skóre**, prahy se uplatňují až při čtení. | Každý čtenář může mít jiné prahy a ladění prahů nestojí žádné volání LLM. |
| R4 | Revize nevrací „procento pravdivosti", ale štítek ověřenosti a rozpad na tvrzení. | U čerstvých zpráv model pravdu nepozná. Umí ale porovnat zdroje, dohledat primární zdroj a označit tvrzení z jediného zdroje. |
| R5 | Plný text článku se stahuje jen pro revizi a nikde se nezobrazuje. | Menší zátěž webů vydavatelů a menší riziko s autorskými právy. UI ukazuje vlastní shrnutí a odkazy na zdroje. |
| R6 | .NET 10, PostgreSQL s pgvector, React PWA, jeden Docker image. | Stejný styl jako Heblo, jen na aktuálním LTS (.NET 8 je od listopadu 2026 bez podpory). |
| R7 | Databáze je nová DB na existujícím PostgreSQL serveru Hebla, s vlastní rolí. | Žádný další server. Rozšíření `vector` už na tom serveru běží. |
| R8 | Modely jsou konfigurace, ne konstanta v kódu. U každého hodnocení se ukládá model a verze promptu. | Ceny a kvalita se budou ladit (viz kapitola 9) a staré skóre musí jít odlišit od nového. |
| R9 | První verze nemá uživatelské účty. Přístup je přes pozvánkový odkaz, profil prahů je uložený na serveru pod anonymním ID. | Sdílení s pár lidmi bez stavby přihlašování. Účty lze doplnit později. |

## 3. Architektura

```
                 ┌──────────────────────────── jeden kontejner ───────────────────────────┐
 RSS feedy ─────▶│ Ingest ─▶ Embedding ─▶ Clustering ─▶ Triáž ─▶ Revize ─▶ Digest         │
                 │   (Hangfire recurring jobs, každý krok čte frontu z DB)                │
                 │                                                                        │
 prohlížeč/PWA ◀─│ ASP.NET Core API  +  statické soubory React PWA  +  /feed.xml  +  MCP  │
                 └───────────────┬───────────────────────────┬────────────────────────────┘
                                 │                           │
                        PostgreSQL + pgvector        Claude API, embedding API, e-mail
```

Kroky pipeline spolu nekomunikují přímo. Každý krok si z databáze vybere řádky ve stavu, který mu patří, zpracuje je a posune stav. Pád kteréhokoli kroku tak nic neztratí a krok lze pustit znovu.

Stavy článku: `new` → `embedded` → `clustered` → `triaged` (nebo `failed` s počtem pokusů).

### Struktura repa

```
src/
  CalmNews.Core/            doména, pipeline, rozhraní (bez závislosti na infrastruktuře)
  CalmNews.Infrastructure/  EF Core, RSS klient, Claude klient, embedding klient, e-mail
  CalmNews.Api/             host: API, Hangfire joby, statické soubory, MCP endpoint
  CalmNews.Eval/            konzolová aplikace pro prototyp a vyhodnocení promptů
web/                        React + Vite PWA
tests/
  CalmNews.Tests/           unit a integrační testy (Testcontainers s pgvector)
eval/                       zlatá sada: označené články a páry pro deduplikaci
infra/                      Bicep
docs/
```

## 4. Datový model

Tabulky v PostgreSQL, migrace přes EF Core. Vektory mají 512 dimenzí (viz 5.2).

| Tabulka | Klíčové sloupce | Poznámka |
|---|---|---|
| `sources` | `id`, `name`, `feed_url`, `language`, `enabled`, `etag`, `last_modified`, `last_fetched_at`, `last_error`, `weight` | `weight` je důvěryhodnost zdroje 0–1, ručně nastavená. |
| `articles` | `id`, `source_id`, `url_canonical` (unikátní), `guid`, `title`, `perex`, `published_at`, `fetched_at`, `content_hash`, `embedding vector(512)`, `cluster_id`, `status`, `attempts` | Plný text se neukládá. |
| `article_scores` | `article_id`, `categories jsonb`, `significance`, `sensationalism`, `negativity`, `content_type`, `geo_scope`, `neutral_title`, `one_line_summary`, `model`, `prompt_version`, `scored_at` | Vztah 1:1 k článku. Oddělená tabulka kvůli případnému přehodnocení novou verzí promptu. |
| `keywords` + `article_keywords` | `keyword` (lemma, malými písmeny), `kind` (`topic`, `person`, `org`, `place`) | Slouží k filtrování a k dotazům přes MCP. |
| `clusters` | `id`, `first_seen_at`, `last_article_at`, `article_count`, `source_count`, `significance`, `sensationalism`, `negativity`, `categories jsonb`, `neutral_title`, `review_status`, `review_count`, `centroid vector(512)` | Agregáty se přepočítají při každém přidání článku. |
| `cluster_reviews` | `id`, `cluster_id`, `verdict`, `summary`, `context`, `claims jsonb`, `sources jsonb`, `primary_source_url`, `hype_score`, `confidence`, `unknowns`, `model`, `prompt_version`, `created_at`, `input_tokens`, `output_tokens`, `search_count` | Historie revizí zůstává, platí poslední. |
| `profiles` | `id` (náhodné UUID), `name`, `thresholds jsonb`, `digest_email`, `digest_hour`, `created_at` | `thresholds` drží prahy podle kategorií a globální minimum významnosti. |
| `invites` | `token`, `note`, `created_at`, `revoked_at` | Pozvánkové odkazy. |
| `digests` | `id`, `profile_id`, `date`, `cluster_ids`, `sent_at` | Zabraňuje dvojímu odeslání a opakování událostí. |
| `llm_usage` | `day`, `stage`, `model`, `calls`, `input_tokens`, `output_tokens`, `searches` | Podklad pro denní rozpočet a sledování nákladů. |

Indexy: HNSW nad `articles.embedding` (`vector_cosine_ops`), b-tree nad `articles(status)`, `articles(published_at)`, `clusters(last_article_at)`, GIN nad `clusters.categories`.

## 5. Pipeline

### 5.1 Sběr (každých 15 minut)

1. Pro každý povolený zdroj pošli podmíněný GET (`If-None-Match`, `If-Modified-Since`). Odpověď 304 znamená konec.
2. Rozparsuj RSS 2.0 i Atom, z každé položky vezmi titulek, perex (bez HTML), odkaz, GUID a čas vydání.
3. Kanonizuj URL: malá písmena v hostiteli, bez fragmentu, bez sledovacích parametrů (`utm_*`, `fbclid`, `dop_*` a podobně).
4. Vlož přes `ON CONFLICT (url_canonical) DO NOTHING`. Druhá pojistka proti přesným duplicitám je `content_hash` z normalizovaného titulku a perexu v rámci zdroje.
5. Chyby zdroje zapiš do `sources.last_error`. Po pěti chybách v řadě se zdroj dočasně přeskočí a zaloguje se varování.

Pravidla slušnosti: jedno spojení na hostitele, vlastní `User-Agent` s odkazem na repo, timeout 20 s.

Okno 15 minut je bezpečné: nejrychlejší měřený feed (iRozhlas) drží 20 položek za zhruba 4,5 hodiny.

### 5.2 Embedding

Text pro embedding je `titulek + "\n" + perex`. Model `text-embedding-3-small` s parametrem `dimensions: 512`. Volá se po dávkách až 100 článků. Claude API embedding endpoint nemá, proto druhý dodavatel.

### 5.3 Deduplikace a clustering

Pro každý článek ve stavu `embedded`:

1. Najdi 5 nejbližších článků z posledních 72 hodin podle kosinové podobnosti.
2. Podobnost ≥ `T_high`: přidej článek do clusteru nejbližšího souseda.
3. Podobnost < `T_low`: založ nový cluster.
4. Mezi prahy: rozhodnutí se odloží na triáž. Ta dostane až 3 kandidátní clustery (věcný titulek a čas) a vrátí, ke kterému článek patří, nebo že k žádnému.
5. Přepočítej agregáty clusteru (viz 5.5).

Výchozí hodnoty `T_high = 0,82` a `T_low = 0,68` jsou odhad. Skutečné hodnoty určí fáze 0 na označených párech (viz 10).

Jednou denně běží slučování: dva clustery s podobností centroidů nad `T_high` a překryvem v čase se spojí. Řeší to případ, kdy o stejné události vyšly první články ve stejné minutě.

### 5.4 Triáž (jedno volání na článek)

Vstup: titulek, perex, zdroj, čas, kategorie z RSS (pokud je feed má) a případní kandidáti na cluster. Obsah článku se vkládá jako data v označeném bloku, instrukce v něm model ignoruje.

Výstup je strukturovaný JSON (`output_config.format`):

| Pole | Typ | Význam |
|---|---|---|
| `categories` | objekt, hodnoty 0–1 | `domestic_politics`, `world_politics`, `war_security`, `economy`, `business`, `crime_accidents`, `justice`, `health`, `science`, `tech`, `society`, `culture`, `sport`, `celebrity_lifestyle`, `weather_disasters`, `local` |
| `significance` | 0–10 | Podle rubriky: kolika lidí se to týká, jak dlouho, jak vratné to je, jestli jde o novou informaci. |
| `sensationalism` | 0–10 | Rozdíl mezi tím, co slibuje titulek, a tím, co říká perex. Emotivní slova, otazníky, „šok", neurčitá zájmena. |
| `negativity` | 0–10 | Míra negativního obsahu bez ohledu na význam. |
| `content_type` | enum | `news`, `analysis`, `commentary`, `interview`, `live`, `advertorial`, `other` |
| `geo_scope` | enum | `local`, `cz`, `europe`, `world` |
| `keywords` | pole, 3–8 | Česky, základní tvar, s druhem (`topic`, `person`, `org`, `place`). |
| `neutral_title` | text | Věcný titulek do 90 znaků, bez hodnocení a bez otázky. |
| `one_line_summary` | text | Jedna věta, co se stalo. |
| `cluster_choice` | ID nebo `null` | Jen když článek dostal kandidáty. |

Rubrika významnosti má v promptu ukotvené příklady pro hodnoty 2, 5 a 8, aby skóre neujíždělo mezi verzemi.

Chování při chybách: odpověď se čte jen při `stop_reason = end_turn`. `schema_enforcement_failed`, `refusal` a `max_tokens` zvyšují `attempts`, po třech pokusech jde článek do `failed` a do clusteru se počítá bez skóre.

### 5.5 Agregace clusteru

- `significance` = maximum ze skóre článků vážených důvěryhodností zdroje, plus bonus `min(1,5; 0,5 × (source_count − 1))`.
- `sensationalism` a `negativity` = medián přes články.
- `categories` = průměr přes články.
- `neutral_title` = věcný titulek článku od zdroje s nejvyšší vahou. Po revizi ho nahradí titulek z revize.

### 5.6 Revize (jen důležité události)

Spouští se každých 30 minut pro clustery, které splní aspoň jedno:

- `significance ≥ 6,5`,
- `source_count ≥ 4` a `significance ≥ 5`.

Opakovaná revize: když se počet zdrojů od poslední revize zdvojnásobí, nebo když je verdikt `developing` a uplynulo 6 hodin. Nejvýš 3 revize na cluster. Nad tím vším je **denní strop počtu revizí** (výchozí 25), který se čte z `llm_usage`. Po jeho vyčerpání mají přednost clustery s nejvyšší významností další den.

Vstup: titulky, perexy a odkazy všech článků clusteru. Pro nejvýš 3 články od různých zdrojů se stáhne plný text (s respektem k `robots.txt`, bez obcházení paywallu) a předá se modelu. Model má k dispozici nástroj `web_search`.

Zadání pro model: najdi primární zdroj (tisková zpráva, úřad, studie, záznam), porovnej, v čem se zdroje shodují a v čem liší, odděl fakta od tvrzení a spekulací, zhodnoť, jestli titulky odpovídají obsahu, a doplň kontext potřebný k pochopení.

Výstup (strukturovaný JSON):

| Pole | Význam |
|---|---|
| `verdict` | `confirmed` (víc nezávislých zdrojů nebo primární zdroj), `single_source`, `developing`, `disputed`, `misleading` (jádro pravdivé, podání zavádějící), `likely_false` |
| `neutral_title`, `summary` | Věcný titulek a shrnutí ve 3–5 větách. |
| `claims[]` | Jednotlivá tvrzení se stavem `confirmed` / `reported` / `disputed` / `speculation` a odkazy. |
| `primary_source_url` | Pokud existuje. |
| `hype_score` | 0–10, nakolik podání zprávy přehání její skutečný dopad. |
| `context`, `unknowns` | Co je dobré vědět a co se zatím neví. |
| `confidence` | `low` / `medium` / `high` |
| `sources[]` | URL, ze kterých model vycházel. |

Dvě technické věci, se kterými implementace počítá:

- Při kombinaci `web_search` a strukturovaného výstupu JSON neobsahuje citace. Odkazy proto model vypisuje do pole `sources[]` a kód je ověří proti URL, které se skutečně vrátily v blocích `web_search_tool_result`. Odkaz, který ve výsledcích hledání nebyl a není ani mezi články clusteru, se zahodí.
- Serverové nástroje můžou skončit s `stop_reason = pause_turn`. Odpověď se pak beze změny přidá do konverzace a požadavek se pošle znovu.

### 5.7 Doručení

- **Denní přehled e-mailem** v hodinu z profilu (výchozí 7:00 Europe/Prague). Obsahuje nejvýš 10 událostí za posledních 24 hodin, které projdou prahy profilu a ještě v žádném přehledu nebyly. Pořadí podle významnosti.
- **Web/PWA**: seznam událostí s filtrem podle kategorií a prahů, detail události s verdiktem, tvrzeními a odkazy na všechny zdroje.
- **RSS výstup** `/feed.xml?profile=…` se stejným obsahem jako přehled, pro čtečky.
- **MCP server** (fáze 5): nástroje `search_events`, `get_event`, `top_events` nad stejnou databází.

### 5.8 Retence

Noční job smaže články, clustery, revize a přehledy starší než 30 dní (podle `last_article_at` u clusteru, aby se nerozbily běžící události). Potom `VACUUM (ANALYZE)` nad dotčenými tabulkami. Tabulka `llm_usage` se nemaže.

Odhad velikosti: zhruba 1 000–1 500 článků denně, tedy do 45 000 řádků v okně 30 dní. S vektory o 512 dimenzích a indexy vychází databáze na nízké stovky MB.

## 6. API

| Metoda | Cesta | Účel |
|---|---|---|
| GET | `/api/events?from&to&categories&minSignificance&maxSensationalism&q` | Seznam událostí, prahy z profilu lze přepsat parametry. |
| GET | `/api/events/{id}` | Detail: revize, tvrzení, články, zdroje. |
| GET / PUT | `/api/profile` | Prahy a nastavení přehledu. |
| POST | `/api/invites/{token}/accept` | Založí profil a nastaví cookie. |
| GET | `/feed.xml` | RSS výstup. |
| GET | `/api/admin/status` | Stav zdrojů, fronty, dnešní spotřeba (jen s admin klíčem). |
| POST | `/mcp` | MCP server (fáze 5). |

DTO jsou třídy, ne recordy, kvůli generátoru OpenAPI klienta.

## 7. Web / PWA

React + Vite + Tailwind, instalovatelná PWA s offline cache posledního načteného přehledu.

Obrazovky:

1. **Přehled**: dnešní události jako karty (věcný titulek, jedna věta, štítek ověřenosti, počet zdrojů, kategorie).
2. **Detail události**: shrnutí, tvrzení se stavem, kontext, co se neví, seznam zdrojových článků s původními titulky.
3. **Nastavení**: posuvník minimální významnosti, maximum senzace, váha nebo vypnutí jednotlivých kategorií, e-mail a hodina přehledu.

Seznam je záměrně konečný. Žádné nekonečné scrollování ani notifikace při každé nové zprávě.

## 8. Infrastruktura a provoz

- **Resource group** `rg-calmnews`: Web App for Containers (Linux, Always On), Key Vault, Application Insights, Azure Communication Services pro e-mail.
- **Databáze**: nová DB `calmnews` na existujícím PostgreSQL serveru, role `calmnews_app` s právy jen na tuto DB, `CREATE EXTENSION vector`, `Max Pool Size=10`, aby aplikace nemohla vyčerpat spojení sdíleného serveru.
- **Tajné údaje** jen v Key Vaultu (`ConnectionStrings--Default`, `Anthropic--ApiKey`, `OpenAI--ApiKey`, `Email--ConnectionString`, `Admin--Key`). Aplikace je čte přes managed identity.
- **Image**: GitHub Container Registry.
- **CI/CD** (GitHub Actions): na PR build, testy, lint. Na `main` build image a nasazení. Přihlášení do Azure přes OIDC, bez uložených hesel.
- **Migrace** se aplikují při startu aplikace. Instance je jedna, takže souběh nehrozí.
- **IaC**: Bicep v `infra/`, nasazení resource group jedním příkazem.
- **Monitoring**: health endpoint, alert na „žádný nový článek 2 hodiny", na selhávající zdroj a na 80 % denního rozpočtu revizí.

Před nasazením je potřeba ověřit dvě věci, ke kterým jsem z prostředí, kde plán vznikal, neměl přístup:

- jestli je PostgreSQL server dostupný z nové aplikace (firewall, nebo privátní síť s nutnou VNet integrací),
- jestli jeho velikost unese další databázi s HNSW indexem.

## 9. Modely a náklady

Ceny za milion tokenů (vstup / výstup) k prosinci 2026: Haiku 5.5 0,10 / 0,50 USD, Sonnet 5.6 2 / 10 USD, Opus 5.6 4 / 20 USD.

Předpoklady odhadu: 1 200 článků denně, triáž zhruba 1 900 vstupních a 500 výstupních tokenů na článek, 25 revizí denně po zhruba 30 000 vstupních a 2 000 výstupních tokenech. Spotřeba revize s vyhledáváním je největší neznámá a cena za samotná vyhledávání v odhadu není.

| Krok | Model | Odhad za měsíc |
|---|---|---|
| Triáž | Haiku 5.5 | ~15 USD |
| Triáž | Opus 5.6 | ~630 USD |
| Revize | Sonnet 5.6 | ~60 USD |
| Revize | Opus 5.6 | ~120 USD |
| Embedding | text-embedding-3-small | pod 1 USD |

Navržené výchozí nastavení: triáž na Haiku 5.5, revize na Opus 5.6. Fáze 0 změří skutečnou spotřebu i kvalitu obou variant revize a podle toho se rozhodne. Opus 5.6 vyžaduje u organizace 30denní uchovávání dat.

Pojistky proti překvapení na faktuře: denní strop revizí, `max_uses` u vyhledávání (výchozí 5 na revizi), záznam spotřeby v `llm_usage` a alert.

### Naměřeno 1. 1. 2027

Triáž 369 článků a 15 revizí každým modelem nad stejnými událostmi:

| Krok | Model | Tokeny (vstup / výstup) | Cena za kus | Za měsíc |
|---|---|---|---|---|
| Triáž | Haiku 5.5 | 2 970 / 470 | 0,0005 USD | ~20 USD při 1 200 článcích denně |
| Revize | Opus 5.6 | 58 760 / 3 306, 3,9 hledání | 0,34 USD | ~255 USD při 25 denně, **~102 USD při 10 denně** |
| Revize | Sonnet 5.6 | 78 470 / 3 955, 3,7 hledání | 0,23 USD | ~175 USD při 25 denně, ~70 USD při 10 denně |

Revize jsou zhruba dvakrát dražší než odhad, hlavně kvůli textům z vyhledávání. Proto je výchozí strop **10 revizí denně** místo 25: drží náklady u původního odhadu a odpovídá nejvýš deseti událostem v denním přehledu. Model zůstává Opus 5.6. Která varianta je přesnější, ukáže až ruční označení zlaté sady.

Možnosti, jak náklady dál snížit, pokud to bude potřeba: Batch API pro triáž (poloviční cena, zpoždění do hodiny), více článků v jednom volání triáže, vyšší práh revize.

## 10. Vyhodnocování kvality

Bez měření nejde poznat, jestli změna promptu pomohla. Proto vznikne malá zlatá sada v `eval/`:

- 200 článků z jednoho dne s ručně zadanou významností (nízká / střední / vysoká), hlavní kategorií a příznakem senzace,
- 60 párů článků označených „stejná událost" / „jiná událost" pro nastavení prahů deduplikace,
- 15 událostí s ručně napsaným očekávaným verdiktem revize.

`CalmNews.Eval` sadu projde a vypíše shodu. Pouští se ručně před každou změnou promptu nebo modelu, ne v CI, protože stojí peníze.

Cílové hodnoty: shoda pásma významnosti ≥ 80 %, hlavní kategorie ≥ 90 %, přesnost deduplikace ≥ 95 % při úplnosti ≥ 85 %.

## 11. Fáze

Každá fáze končí něčím, co se dá spustit a zkontrolovat.

### Fáze 0: prototyp a měření

1. Kostra řešení, `CalmNews.Eval`, RSS klient s testy na uložených vzorcích feedů.
2. Stažení jednoho dne ze všech zdrojů do souboru.
3. Prompt triáže a strukturovaný výstup, běh nad staženým dnem.
4. Ruční označení zlaté sady (200 článků, 60 párů). Tohle je práce pro člověka, zhruba 2 hodiny.
5. Embedding a nastavení `T_high` / `T_low` podle párů.
6. Prompt revize, běh nad 15 událostmi na Sonnetu 5.6 i Opusu 5.6, změřená spotřeba.

Hotovo, když: existuje tabulka shody se zlatou sadou, cílové hodnoty z kapitoly 10 jsou splněné nebo je jasné, proč ne, a kapitola 9 má skutečná čísla místo odhadů.

### Fáze 1: pipeline bez revize

1. Databáze, migrace, entita zdrojů se seedem z kapitoly 12.
2. Joby sběru, embeddingu, clusteringu, triáže a retence v Hangfire.
3. `/api/admin/status`, logování, `llm_usage`.
4. Infrastruktura v Bicepu, CI/CD, nasazení.
5. Denní přehled e-mailem pro jeden napevno daný profil.

Hotovo, když: aplikace běží 7 dní bez zásahu, každý den přijde přehled a neobsahuje duplicitní událost.

### Fáze 2: revize

1. Stahování plných textů s respektem k `robots.txt`.
2. Job revize s vyhledáváním, ověřování `sources[]`, zpracování `pause_turn`.
3. Denní strop, opakované revize, alert na rozpočet.
4. Verdikt a tvrzení v e-mailovém přehledu.

Hotovo, když: každá událost v přehledu má štítek ověřenosti a aspoň jeden ověřený odkaz a denní náklady drží pod stropem.

### Fáze 3: web a profily

1. API pro události a profil, pozvánky.
2. PWA: přehled, detail, nastavení.
3. Přehled e-mailem podle profilu, RSS výstup.

Hotovo, když: druhý člověk si přes pozvánku nastaví vlastní prahy a dostává jiný přehled než já.

### Fáze 4: ladění

Slučování clusterů, úprava vah zdrojů podle zkušenosti, zpětná vazba „tohle mě nezajímá / tohle chybělo" jako podklad pro rozšíření zlaté sady.

### Fáze 5: MCP server

Nástroje `search_events`, `get_event`, `top_events` nad existujícím API, přístup přes stejný token jako profil.

## 12. Zdroje

Ověřeno 2027-01-01. Objem je měřený ve sváteční den, v běžný den bude vyšší. Součet dává zhruba 550 článků za den, plán proto počítá s 1 000–1 500.

| Zdroj | Feed | Položek/den (měřeno) | Perex (znaků) |
|---|---|---|---|
| ČT24 | `https://ct24.ceskatelevize.cz/rss` | ~24 | ~410 |
| iROZHLAS | `https://www.irozhlas.cz/rss/irozhlas` | ~109 | ~350 |
| Seznam Zprávy | `https://www.seznamzpravy.cz/rss` | ~28 | ~185 |
| Novinky.cz | `https://www.novinky.cz/rss` | ~64 | ~290 |
| iDNES.cz | `https://servis.idnes.cz/rss.aspx?c=zpravodaj` | ~45 | ~200 |
| Lidovky.cz | `https://servis.lidovky.cz/rss.aspx` | ~28 | ~190 |
| Deník N | `https://denikn.cz/feed/` | ~13 | ~220 |
| Hospodářské noviny | `https://hn.cz/?m=rss` | ~19 | ~250 |
| E15 | `https://www.e15.cz/rss` | ~19 | ~310 |
| Deník.cz | `https://www.denik.cz/rss/zpravy.html` | ~60 | ~320 |
| České noviny (ČTK) | `https://www.ceskenoviny.cz/sluzby/rss/zpravy.php` | ~50 | ~200 |
| Forum24 | `https://www.forum24.cz/feed` | ~35 | ~1 600 |
| Echo24 | `https://echo24.cz/rss/s/homepage` | ~23 | ~350 |
| Respekt | `https://www.respekt.cz/api/rss` | ~13 | ~145 |
| BBC World | `https://feeds.bbci.co.uk/news/world/rss.xml` | ~17 | ~110 |
| The Guardian World | `https://www.theguardian.com/world/rss` | ~11 | ~580 |

Nefunkční nebo k prověření: Aktuálně.cz (`https://www.aktualne.cz/rss/` vrací půl roku staré položky), Reuters (veřejný RSS nenabízí), Politico Europe (feed se nepodařilo rozparsovat).

Výběr zdrojů a jejich váhy důvěryhodnosti jsou redakční rozhodnutí, které má udělat člověk. Seznam výše je technicky ověřený výchozí stav, ne doporučení.

## 13. Rizika

| Riziko | Dopad | Opatření |
|---|---|---|
| Revize označí pravdivou zprávu jako spornou nebo naopak. | Ztráta důvěry v celý přehled. | Štítky místo procent, viditelné zdroje u každého tvrzení, pole `confidence`, zlatá sada. |
| Filtr negativity skryje důležitou špatnou zprávu. | Čtenář o něčem podstatném neví. | Významnost má přednost: událost nad prahem významnosti projde bez ohledu na negativitu. |
| Vydavatel změní nebo zruší feed. | Zdroj tiše vypadne. | `last_error`, alert, stránka stavu. |
| Autorská práva při veřejném provozu. | Právní spor. | Vlastní shrnutí a odkazy, žádné plné texty, přístup jen na pozvánku. Veřejné spuštění až po právní konzultaci. |
| Text článku obsahuje instrukce pro model. | Zmanipulované skóre nebo shrnutí. | Obsah je v promptu oddělený jako data, výstup je strukturovaný, model nemá žádný nástroj s vedlejšími účinky. |
| Náklady na revize vyletí. | Vyšší účet. | Denní strop, `max_uses`, alert na 80 %. |
| Sdílený databázový server. | Zátěž calm-news zpomalí Heblo. | Omezený connection pool, malé dávky, retence. Při potížích přesun na vlastní server. |

## 14. Otevřené otázky

1. **Model pro revizi**: Opus 5.6, nebo Sonnet 5.6? Rozhodne se po měření ve fázi 0.
2. **Hosting**: vlastní App Service plán (plná izolace, zhruba 13 USD měsíčně za B1), nebo sdílený plán s Heblem (bez dalších nákladů, ale sdílené CPU a paměť)?
3. **Zdroje**: je seznam v kapitole 12 správný výchozí výběr? Přidat regionální nebo oborové weby?
4. **Jazyk přehledu** u zahraničních zpráv: překládat shrnutí do češtiny (plán s tím počítá), nebo nechat v originále?
5. **E-mail**: stačí Azure Communication Services, nebo použít poskytovatele, kterého už používá Heblo?
