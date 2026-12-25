# 社区翻译 / Community translations

官方随包语言文件 / Bundled localization: [`mod/Localization/`](../../mod/Localization/).

- 新语言或社区译文：在本目录新增 `<locale>.csv`（例如韩语 `ko.csv`），通过 Pull Request 提交。不要覆盖官方文件。
- 修正现有官方译文：在 PR 中直接修改对应的 `mod/Localization/<locale>.csv`，或只提交更改的键供维护者确认。提交说明写明语言、基于哪个版本、哪些内容已在游戏内核对。
- 投稿目录不是游戏读取目录。测试时先备份本地文件，在游戏的模组目录 `Localization/` 放入译文，切到目标语言重启验证。工坊更新可能覆盖本地修改。

- For a new language or a community translation, open a pull request adding `<locale>.csv` here (for example, `ko.csv` for Korean). Do not overwrite bundled files.
- For fixes to a bundled translation, edit the relevant file under `mod/Localization/` in a pull request, or share just the changed keys for review. Note the language, mod version, and what you tested in-game.
- The game does not read this submissions folder. Back up any local files, copy your translation into the installed mod's `Localization/` folder, select the target language, and restart the game to test it. Workshop updates may overwrite local edits.

## 可复制给 AI 助手

```text
帮我为《深空当铺：可能是偷的》的超梦扩展制作社区译文。先问我的目标语言和游戏实际使用的语言代码；只读我提供的文件或这个仓库里当前版本的 mod/Localization/en.csv。仅修改每行第一个逗号后的显示文字，不改键名、注释、顺序和原有引号或转义方式。保留 {0}、{1} 等占位符、字面量 \n 和富文本标记。不要新增、删掉或重复键，不要改代码、数值或触发条件；不确定的用词另列出来，不要往 CSV 塞注释。
如果我翻译的是 Surplus Value 支线，en.csv 没有的 story_sv_* 键请以同版本 ja.csv 或 ru.csv 为键名参考，不要杜撰键。从 1.0.8-a 起，所有游戏支持的语言均可通过各自的 CSV 读取这些剧情键，无需修改 DLL；缺少的剧情键会回退到原有文本。
保存成 UTF-8 的 <locale>.csv，检查键列表、重复键、占位符、转义和格式，并告诉我哪些项目还没在游戏里验证。新语言建议提交到 translations/community/<locale>.csv；已有官方语言优先提交对应文件的最小修改。给我一个可用于 GitHub Pull Request 的标题、变更摘要和测试说明；只在我审核后再提交，不自动发布。
```

## Copy this into your AI assistant

```text
Help me prepare a community translation for Braindance Expansion for Probably Stolen. Ask me for my target language and the locale code used by the game. Read only the files I provide or this repository's current mod/Localization/en.csv. Translate only the visible text after the first comma on each row. Keep keys, comments, row order, quoting and escapes unchanged. Preserve placeholders like {0} and {1}, literal \n, and rich-text markup. Do not add, remove, or duplicate keys, or change code, game values, or triggers. List uncertain terms separately, not in the CSV.
For the Surplus Value storyline, use the matching ja.csv or ru.csv as the reference for any story_sv_* keys missing from en.csv. Do not invent keys. Starting with 1.0.8-a, any locale supported by the game can load these story keys from its own CSV without modifying the DLL. Missing keys fall back to the original dialogue.
Save as UTF-8 <locale>.csv and check key coverage, duplicates, placeholders, escapes, and formatting. Tell me what still needs in-game verification. For a new language, propose translations/community/<locale>.csv; for a bundled locale, propose the smallest edit to its existing file. Give me a GitHub pull request title, summary and testing notes to review. Do not submit or publish anything automatically.
```
