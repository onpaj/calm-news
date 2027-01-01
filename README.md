# calm-news

Zpravodajský přehled bez senzací. Aplikace stahuje RSS významných médií, každý článek jednou ohodnotí (kategorie, významnost, míra senzace), spojí články o stejné události a důležité události nechá ověřit modelem s vyhledáváním na webu. Výsledkem je krátký denní přehled s věcnými titulky a štítkem ověřenosti.

- [Implementační plán](docs/implementation-plan.md)
- [Provoz: spuštění, nasazení, správa, lokální worker](docs/provoz.md)
- [Jak spustit měření](eval/README.md)

Testy: `dotnet test` (.NET 10 SDK a Docker), ve složce `web` `npm test`.
