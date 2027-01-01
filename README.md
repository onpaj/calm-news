# calm-news

A news digest without sensationalism. The application downloads the RSS feeds of major media, scores each article once (categories, significance, sensationalism), joins articles about the same event, and has important events fact-checked by a model with web search. The result is a short daily digest with factual headlines and a verification label.

- [Infrastructure: what runs where](docs/infrastructure.html) (a page with a diagram, open it in a browser)
- [Operations: running, deployment, administration, local worker](docs/operations.md)
- [Implementation plan](docs/implementation-plan.md)
- [How to run the measurements](eval/README.md)

Tests: `dotnet test` (.NET 10 SDK and Docker), and `npm test` in the folders `web` and `release` (Node 26.13 or newer for `release`).

Commits and pull request titles follow [Conventional Commits](https://www.conventionalcommits.org), because the version is computed from the commits. CI checks them. A title counts only when the pull request is squashed: with a merge commit, `feat` or `!` has to be on a commit.

Code, comments and documentation are in English. The product itself is for Czech readers, so its web pages, e-mails, prompts and the sample data in tests are in Czech.
