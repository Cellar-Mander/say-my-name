<p align="center"><img src="SayMyName/images/icon.png" alt="Say My Name logo: a speech bubble saying &quot;Hey You&quot;" width="128"></p>

<h1 align="center">Say My Name</h1>

A Dalamud plugin for FINAL FANTASY XIV that alerts you when other players call for you in chat, so you notice even while busy or looking away.

Alerts can be configured to trigger on certain criteria and chat message content appearing:
- **Name**: your character's name or nicknames, even stretched (Aliiice) or spelled out (A-L-I-C-E)
- **Custom**: your own words and phrases
- **You**: a player targeting you says "you", "your", "thou", "thine" and the like
- **Emote**: a player uses an emote on you, when a chat tab shows it; "you" in the line is coloured
- **Target Speaks**: your current target says something while targeting you

Each alert can play a sound, colour the matched words and colour inactive chat tabs that show the line. Choose the channels each alert listens on, the sound's volume, a quiet time between sounds, and the colours.

## Installing

Say My Name is installed from its own plugin repository, not the official Dalamud one.

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, click **+**, make sure it is ticked, then click **Save**:
   ```
   https://raw.githubusercontent.com/Cellar-Mander/say-my-name/main/repo.json
   ```
3. Type `/xlplugins`, search for **Say My Name** and install it.

Updates arrive through the plugin installer like any other plugin.

## Using

Type `/saymyname`, or click the plugin's settings button in `/xlplugins`, to choose which alerts are on and how they look and sound.

## Compatibility

Say My Name has been tested with:

- **Chat 2**: alerts and sounds work, and matched words are coloured but without their glow. Inactive tabs aren't coloured, because Chat 2 replaces the game's chat window, which is where that colouring happens.
- **Party Icons** and **Player Tags**: your own messages are still recognised as yours when these plugins add job, role or sender tags around your name. Player Tags' random-name mode hasn't been tested yet.
- **The game's speech bubbles**: work as normal with highlighted messages.

Using another chat plugin and something looks wrong? [Open an issue](https://github.com/Cellar-Mander/say-my-name/issues).

## Good to know

- This is a third-party plugin. The Dalamud team has not reviewed it, which is why Dalamud warns you when you add a custom repository.
- Everything happens on your computer. The plugin reads chat as it arrives and sends nothing anywhere.
- Parts of this plugin were written with the help of AI coding tools, at the _FILL IN_ level of the [AI usage levels](https://dalamud.dev/plugin-publishing/ai-policy). Every change is reviewed, tested and released by the author. [AI-DECLARATION.md](AI-DECLARATION.md) says what the AI did and what the author did.

## Feedback

Found a bug or have an idea? [Open an issue](https://github.com/Cellar-Mander/say-my-name/issues).

To build or test the plugin from source, see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

Copyright (c) 2026 Cellar Mander.

Say My Name is free software under the GNU Affero General Public License, version 3 or (at your option) any later version (AGPL-3.0-or-later). See [LICENSE.md](LICENSE.md). Releases up to 1.0.0.1 were published under the MIT License and stay available under it.
