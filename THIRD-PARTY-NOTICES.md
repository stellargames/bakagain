# Third-party notices

BaK-Again's own code is MIT-licensed (`LICENSE`), and its documentation and the Kaitai `.ksy`
format specs are CC-BY-4.0 (`LICENSE-docs`). BaK-Again ships **no** content from *Betrayal at
Krondor*: the game reads the player's own copy at runtime.

Bundled or build-time components and their licenses:

| Component | Used for | License |
|---|---|---|
| [MeltySynth](https://github.com/sinshu/meltysynth) 2.4.1, patched (`unity/docs/meltysynth-2.4.1-plain-loop.patch`) | MIDI synthesis | MIT |
| [GeneralUser GS](https://schristiancollins.com/generaluser.php) 2.0.3 by S. Christian Collins | General MIDI soundfont | GeneralUser GS License v2.0 (free use in software projects; text in `unity/Assets/BuiltIn/Audio/GeneralUser-GS-LICENSE.txt`) |
| [UniTask](https://github.com/Cysharp/UniTask) | async/await | MIT |
| [VContainer](https://github.com/hadashiA/VContainer) 1.19.0 | dependency injection | MIT |
| Newtonsoft.Json (Unity package 3.2.2) | JSON | MIT |
| System.Text.Json 8.0.5, System.Text.Encodings.Web 8.0.0, and the transitive `Microsoft.Extensions.*` / `System.*` packages they pull in | JSON, logging abstractions | MIT |
| [Unity glTFast](https://github.com/Unity-Technologies/com.unity.cloud.gltfast) 6.19.0 | glTF models | Apache-2.0 |
| [Simple File Browser](https://github.com/yasirkula/UnitySimpleFileBrowser) 1.7.7 | picking the game folder | MIT |
| [Karambolo.PO](https://github.com/adams85/po) 1.13.0 + Karambolo.Common 3.4.1 | reading gettext PO language packs | MIT |
| [MessageFormat](https://github.com/jeffijoe/messageformat.net) 8.0.0 | ICU MessageFormat templates (plurals, reordering) in translations | MIT |
| [LZMA SDK](https://www.7-zip.org/sdk.html) 26.05 by Igor Pavlov (decoder-side C# vendored in `src/GameData/Setup/Lzma/`) | reading the GOG installer's compressed data | Public domain |
| [Victor Mono](https://rubjo.github.io/victor-mono/) | debug/monospace text | SIL OFL 1.1 |
| [Alegreya](https://github.com/huertatipografica/Alegreya) Medium + Medium Italic (static instances of the Google Fonts variable font, wght 500) | Enhanced-mode game font and the data-files (meta) menu | SIL OFL 1.1 |
| Liberation Sans (TextMesh Pro default) | fallback text | SIL OFL 1.1 |

Unity engine packages (`com.unity.*`) are used under the Unity Companion License / Unity Terms of
Service and are fetched by the Unity Package Manager, not redistributed in this repository.

*Betrayal at Krondor* is © its respective rights holders. BaK-Again is an unofficial fan project
and is not affiliated with or endorsed by them.
