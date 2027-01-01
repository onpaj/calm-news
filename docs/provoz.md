# Provoz

## Lokálně

Potřebuješ Docker. Klíče `ANTHROPIC_API_KEY` a `OPENAI_API_KEY` patří do `.env` v kořeni repa.

```sh
docker compose up --build                     # jen web a API, nic se nestahuje ani neplatí
JOBS_ENABLED=true docker compose up --build   # i se sběrem a modely, nejvýš 2 revize denně
```

Aplikace běží na http://localhost:5080. Vstup je na pozvánku, lokální klíč správce je `e2e`:

```sh
curl -X POST -H 'X-Admin-Key: e2e' -H 'Content-Type: application/json' -d '{"note":"já"}' http://localhost:5080/api/admin/invites
```

Testy: `dotnet test` (potřebuje Docker), v `web/` pak `npm test` a proti spuštěné aplikaci `npm run e2e`.

## Nasazení

- Prostředky v Azure vytváří a mění `infra/deploy.sh` (skupina `rg-calmnews`). Jde spouštět opakovaně: hesla vytvoří jen poprvé a běžící verzi nechá být.
- Po sloučení verze s lokálním workerem spusť `infra/deploy.sh` ještě jednou, i když už nasazeno máš: vytvoří klíč workeru a nové upozornění.
- Kód nasazuje GitHub Actions po každém sloučení do `main`, když projdou testy.
- Migrace databáze se spustí samy při startu aplikace.

## Správa

Klíč správce je v Key Vaultu:

```sh
VAULT=$(az keyvault list -g rg-calmnews --query '[0].name' -o tsv)
URL=https://$(az webapp list -g rg-calmnews --query '[0].defaultHostName' -o tsv)
KEY=$(az keyvault secret show --vault-name "$VAULT" --name Admin--Key --query value -o tsv)

curl -H "X-Admin-Key: $KEY" "$URL/api/admin/status"                       # zdroje, počty, spotřeba
curl -X POST -H "X-Admin-Key: $KEY" "$URL/api/admin/jobs/collect"         # spustit hned: collect, review, digest, retention
curl -X POST -H "X-Admin-Key: $KEY" -H 'Content-Type: application/json' \
  -d '{"note":"komu"}' "$URL/api/admin/invites"                           # nová pozvánka
curl -X DELETE -H "X-Admin-Key: $KEY" "$URL/api/admin/invites/TOKEN"      # zrušit pozvánku
```

Pozvánka jde použít pětkrát, nebo dokud ji nezrušíš. Kdo ji už použil, tomu přístup zůstane.

## Lokální worker

Hodnocení článků a ověřování faktů může místo placeného API dělat tvůj počítač přes `claude` na tvém předplatném. Embeddingy běží dál na OpenAI a platí se, i když worker jede.

Potřebuješ .NET 10 SDK a `claude` v `PATH`, přihlášené na předplatné (ne přes API klíč). Bez přihlášení worker hned skončí s hláškou. CLI spouští bez přístupu k souborům, vyhledávání na webu má jen při ověřování faktů.

Proti Azure (z kořene repa; klíč `Worker--Key` vytvoří první spuštění `infra/deploy.sh`):

```sh
VAULT=$(az keyvault list -g rg-calmnews --query '[0].name' -o tsv)

CALM_SERVER_URL=https://$(az webapp list -g rg-calmnews --query '[0].defaultHostName' -o tsv) \
CALM_WORKER_KEY=$(az keyvault secret show --vault-name "$VAULT" --name Worker--Key --query value -o tsv) \
CALM_CONCURRENCY=4 \
dotnet run --project src/CalmNews.Worker
```

Proti lokálnímu běhu si nejdřív (jen jednou) přidej klíč do `.env` a pak (znovu) spusť aplikaci:

```sh
printf '\nWORKER_KEY=%s\n' "$(openssl rand -hex 24)" >> .env
JOBS_ENABLED=true docker compose up --build     # s API_FALLBACK=false se za Claude nic neplatí
```

a v druhém terminálu worker:

```sh
CALM_SERVER_URL=http://localhost:5080 \
CALM_WORKER_KEY=$(grep '^WORKER_KEY=' .env | cut -d= -f2-) \
CALM_CONCURRENCY=4 \
dotnet run --project src/CalmNews.Worker
```

Živé statistiky ukazuje `--stats`, v dalším terminálu vedle běžícího workeru:

```sh
scripts/worker.sh local --stats     # bez „local“ pro Azure
```

Každé 2 sekundy obnoví počet požadavků a tokenů za poslední minutu, frontu a dnešní volání, tokeny a cenu proti dennímu stropu. Jen čte, takže worker neruší. U řádků `-local` je cena jen orientační: tolik by stálo API, ve skutečnosti je kryje předplatné.

- `CALM_CONCURRENCY` je počet úkolů najednou, 1 až 16 (výchozí 4). Se zapnutým `Pipeline__ApiFallback` nedávej 1: články, které na volné místo čekají moc dlouho, jdou na placené API.
- Ctrl+C worker zastaví, rozdělané úkoly přeruší.
- Když předplatné narazí na limit, server worker do obnovení limitu nepoužívá (neví-li čas, 30 minut). Podle `Pipeline__ApiFallback` mezitím dělá práci přes API, nebo ji nechá čekat. Půlhodinovou pauzu dostane worker i po třech nepovedených úkolech za sebou.
- Placené čerpání nad rámec předplatného (extra usage) nech radši vypnuté. Worker přestane brát práci, jakmile si ho všimne, ale to už se něco zaplatit mohlo.
- Model se od `claude` dozví e-mailovou adresu tvého účtu. Odpověď, ve které se objeví, worker zahodí.
- Se zapnutým `Pipeline__ApiFallback` může článek, který se workeru opakovaně nedaří ohodnotit, v některém z dalších kol skončit na API.
- S vypnutým práce na worker čeká: později ohodnocené události se nemusí dostat do e-mailového přehledu a události starší 24 hodin se už neověřují. Událost ohodnocená později než 24 hodin po svém posledním článku se neobjeví ani v přehledu na webu, ani v e-mailu.
- Jestli je worker připojený, ukáže `/api/admin/status` (`worker`). Jeho spotřeba je tam jako `triage-local` a `review-local`.

## Nastavení nákladů

| Nastavení | Výchozí | Význam |
|---|---|---|
| `Pipeline__MaxReviewsPerDay` | 10 | Strop revizí přes API za den (UTC). Jedna stojí na Opusu zhruba 0,34 USD. |
| `Pipeline__ReviewModel` | `claude-opus-5-6` | `claude-sonnet-5-6` je zhruba o třetinu levnější. |
| `Pipeline__MaxTriagesPerDay` | 3000 | Strop článků ohodnocených přes API za den. |
| `Pipeline__ApiFallback` | `true` | Smí se použít API, když worker nemůže. |
| `Pipeline__MaxLocalReviewsPerDay` | 30 | Strop revizí přes worker za den, ať ti zbude předplatné. Se zapnutým `ApiFallback` jde práce nad strop na placené API. |
| `Pipeline__MaxLocalTriagesPerDay` | 3000 | Totéž pro ohodnocené články, i s placeným API nad stropem. |
| `Pipeline__MaxWaitHours` | 12 | S vypnutým `ApiFallback`: po kolika hodinách čekání článků přijde e-mail. |

Trvalá změna patří do `src/CalmNews.Api/appsettings.json`, ne do portálu: `deploy.sh` nastavení z portálu přepíše.

## Když něco nejde

E-mail přijde vlastníkům předplatného, když dvě hodiny nepřibyl článek, zdroj opakovaně selhává, selhal krok zpracování, dochází denní strop nebo (jen s vypnutým `Pipeline__ApiFallback`) čekají články na lokální worker déle než `Pipeline__MaxWaitHours` (výchozí 12 hodin). V posledním případě worker buď neběží, nebo běží, ale narazil na limit předplatného či denní strop: `worker` v `/api/admin/status` ukáže, jestli je připojený a má pauzu (`coolDownUntil`), strop poznáš z `usageToday` a `limits`. Podrobnosti jsou v Application Insights `appi-calmnews`:

```kusto
traces | where severityLevel >= 2 | order by timestamp desc
```

Hláška `You have reached your specified workspace API usage limits` znamená, že došel měsíční limit útraty nastavený v Claude Console. Po jeho zvýšení se zpracování samo rozběhne při dalším sběru a dožene, co mezitím přibylo. Kvůli samotnému výpadku se žádný článek nezahodí.
