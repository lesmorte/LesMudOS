# What is licensed how

Everything in this repository is the LesMudOS engine and is under the MIT license: see [LICENSE](LICENSE). Use it, change it, ship it, sell it; keep the copyright notice.

That covers:

- `src/` : the driver and its API
- `mudlib/std/`, `mudlib/secure/`, `mudlib/channels/` : the standard library (rooms, items, living things, players, combat, callings and ranks, quests, crafting, light, search, sneaking, factions, renown, the Chronicle, communication, the wizard sandbox, the login and the daemons), including its game rules: they are a generic RPG library
- the demo world: `mudlib/domains/town/`, `mudlib/world/`, `mudlib/classes/`, `mudlib/skills/` (listed in `DEMO_WORLD`)
- `mudlib/wiz/README.md`, `mudlib/Mudlib.csproj`, `LesMudOS.sln` and the other build files
- `tests/` and `deploy/`
- `docs/` and `README.md`

## Games built on the engine

A game kept in its own repository and assembled onto the engine (docs/GAMES.md) has its own terms, and its files are not part of this repository. Legends of Hollowmere, the first, is all rights reserved and kept in a private repository; until 28 November 2026 its world, classes, factions, design documents, website and tests were in this repository under the terms of its own LICENSE-GAME.md, and the history of this repository still holds them under those terms: the MIT license above does not apply to them.

## Contributions

By contributing to this repository you agree that your contribution is licensed under the MIT license.

## Third-party components

The driver uses the .NET runtime and the Roslyn compiler (`Microsoft.CodeAnalysis.CSharp`), both under the MIT license, from Microsoft and the .NET Foundation.
