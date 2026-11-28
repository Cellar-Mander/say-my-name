---
version: "0.1.2"
# FILL IN each level with one of: none, hint, assist, pair, copilot, auto.
# `level` must be the highest of the process levels. A process left out counts as none.
level:
processes:
  design:
  implementation:
  testing:
  documentation:
  review:
  deployment:
---

<!--
Before publishing:
- Fill in every level above and every "FILL IN" below, then delete this comment.
- The D17 policy says AI disclosures must be human-written (https://dalamud.dev/plugin-publishing/ai-policy).
  Everything outside the FILL IN sections was drafted by Claude from facts in the repo, so rewrite it in
  your own words, or check that you'd stand behind it as written.
-->

This format is based on [AI-DECLARATION.md](https://ai-declaration.md/en/0.1.2/).

## Notes

- Developed with Claude Code (Anthropic). Commits it co-wrote end with a `Co-Authored-By: Claude …` trailer, so `git log --grep="Co-Authored-By: Claude"` lists them.
- What the AI did: _FILL IN, specifically. For example, which kinds of work (features, tests, refactors, docs, CI) and how much of each._
- What I did: _FILL IN. For example, the design and spec, deciding what to build, reviewing each change, testing in game, releasing._
- How I check its output:
  - The game-independent logic (matching, highlighting, cooldowns, settings) lives in `SayMyName.Core`, which has no Dalamud reference. Its tests in `SayMyName.Core.Tests` run in CI on every PR.
  - Mutation testing (Stryker.NET) checks whether those tests would catch plausible faults: it runs on every PR that changes Core and in full every night.
  - When the plugin is loaded as a dev plugin, it registers in-game self-tests with Dalamud's self-test registry, and [docs/smoke-test.md](docs/smoke-test.md) is the manual in-game checklist.
  - _FILL IN anything else you do, such as reading every diff before merging._
- Understanding and maintenance: _FILL IN in your own words: how well you know the code, and how you'd fix it after a game patch without AI._
- Assets: _FILL IN who made the icon (`SayMyName/images/icon.png`). If any asset is AI-generated, say so here and in the plugin's description._
- Translations: the plugin is English-only for now. _FILL IN once localisation lands: how the translations were made, and that corrections from native speakers are welcome._

## Where the plugin touches the game

For reviewers, a map of what to look at most closely:

- Chat is read through `IChatGui` events (`TextAlert`, `TargetedAlert`). Matched words are coloured by rewriting the message's text before the game shows it (`ChatHighlighter`).
- Inactive chat tabs are coloured from an `IAddonLifecycle` PreDraw listener on the chat log, which sets the tab name colour the game would otherwise animate (`TabHighlighter`).
- The alert sound is the game's own chat sound effect, played through `UIGlobals.PlaySoundEffect` and scaled in volume (`AlertSound`).
- There are no hooks, no signatures and no network access.
