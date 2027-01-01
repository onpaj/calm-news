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

## Nastavení nákladů

| Nastavení | Výchozí | Význam |
|---|---|---|
| `Pipeline__MaxReviewsPerDay` | 10 | Strop revizí za den (UTC). Jedna stojí na Opusu zhruba 0,34 USD. |
| `Pipeline__ReviewModel` | `claude-opus-5-6` | `claude-sonnet-5-6` je zhruba o třetinu levnější. |
| `Pipeline__MaxTriagesPerDay` | 3000 | Strop ohodnocených článků za den. |

Trvalá změna patří do `src/CalmNews.Api/appsettings.json`, ne do portálu: `deploy.sh` nastavení z portálu přepíše.

## Když něco nejde

E-mail přijde vlastníkům předplatného, když dvě hodiny nepřibyl článek, zdroj opakovaně selhává, selhal krok zpracování nebo dochází denní strop. Podrobnosti jsou v Application Insights `appi-calmnews`:

```kusto
traces | where severityLevel >= 2 | order by timestamp desc
```

Hláška `You have reached your specified workspace API usage limits` znamená, že došel měsíční limit útraty nastavený v Claude Console. Po jeho zvýšení se zpracování samo rozběhne při dalším sběru a dožene, co mezitím přibylo. Kvůli samotnému výpadku se žádný článek nezahodí.
