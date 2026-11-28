---
version: 0.1.2
level: auto
processes:
  design: copilot
  implementation: auto
  testing: pair
  documentation: copilot
  review: copilot
  deployment: copilot
---
This format is based on [AI-DECLARATION.md](https://ai-declaration.md/en/0.1.2/).
## Notes
- Code written with Claude Code. Most commits it made (excepting merge commits) have `Co-Authored-By: Claude …` tagged onto them.
- What the AI did: Wrote the code, unit tests, build framework, autos and smokes, logged changes to the design brief used as part of review and mutant triage.
- What I did: Wrote the initial specifications, designed the prototype, set task requirements, chose the gates the agent needed to pass for the work to be considered complete, reviewed the code output while refining the gates, ran the smoke tests in-game.
- How I check its output:
  1. The game-independent logic (matching, highlighting, cooldowns, settings) lives in `SayMyName.Core`, which has no Dalamud reference. Its unit tests in `SayMyName.Core.Tests` run in CI on every PR.
  2. Mutation testing (Stryker.NET) checks whether the unit tests would catch plausible faults: changed files run through Stryker on every PR that changes Core, favouring mutant kill methods that reduce code complexity rather than introducing new tests or exclusions from checks.
  3. When the plugin is loaded as a dev plugin, it registers in-game self-tests with Dalamud's self-test registry, and [docs/smoke-test.md](docs/smoke-test.md) is the manual in-game checklist run through on relevant changes and kept up to date with said changes.
  4. Revert product code and rerun the related unit tests to determine if tests guard the change.
  5. CI runs actionlint and zizmor to lint GitHub Actions changes.
- Understanding and maintenance: Given a couple of decades working in software dev, yes I'm confident I could debug, triage, and fix anything that I needed to if LLMs disappeared tomorrow.
- Assets: I made the plugin icon myself in Krita, and the font in it is Chilanka.
- Translations: the plugin is English-only for now, though community sourced translations are welcome.

## Where the plugin touches the game

For reviewers, a map of what to look at most closely:
- Chat is read from `IChatGui` events (`TextAlert`, `TargetedAlert`). Matched words are coloured by replacing the message's SeString in `CheckMessageHandled`, before the game shows it (`ChatHighlighter`).
- Targeting is read from `IObjectTable` (`TargetedAlert`).
- Inactive chat tabs are coloured from an `IAddonLifecycle` `PreDraw` listener on the chat log, which writes the tab's `ButtonTextNode->TextColor` directly. Chat log number array is read for the tabs' message counts (`TabHighlighter`).
- The alert sound is taken from game sound effects, played through `UIGlobals.PlaySoundEffect`, then volume controlled with `SoundData.Volume` (`AlertSound`).
- The self-test (`TestHarness*.cs`) only switches on when the plugin is loaded as a dev plugin. It prints fake chat lines and colours tabs to test the alerts.
- The plugin uses no hooks, no signatures, no network access and no IPC.
