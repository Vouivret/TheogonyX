# テスト仕様書: コアループ（神託の連鎖）

- 受け入れ条件: [docs/domain/core-loop.md](../domain/core-loop.md)
- 関連ADR: なし

## テスト観点

種別は「自動」「手動」「廃止」のどれか。自動テストの手順はテストコードに書き、ここには書かない。

| ID | 受け入れ条件 | 観点 | 前提 | 操作 | 期待結果 | 種別 | 実装場所 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| TS-core-loop-001 | AC-core-loop-001 | 森林量の境での木の具合 | 受け入れ条件のとおり | 具合を求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-002 | AC-core-loop-002 | 木の教えの信者の割合で、木が 1 段動く | 受け入れ条件のとおり | 具合を求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-003 | AC-core-loop-003 | 火の禁忌・崇拝と、木が乏しいときの火 | 受け入れ条件のとおり | 具合を求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-004 | AC-core-loop-004 | 住人のいない地域 | 受け入れ条件のとおり | 具合を求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-005 | AC-core-loop-005 | 年表に残す変化と残さない変化 | 受け入れ条件のとおり | 比べる | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-006 | AC-core-loop-006 | 木が乏しいと木組みの家が建たない | 受け入れ条件のとおり | 1 年進める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-007 | AC-core-loop-007 | 火が乏しいと子供と老人だけ弱る | 受け入れ条件のとおり | 1 年進める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-008 | AC-core-loop-008 | 木が乏しいと飢えやすい | 受け入れ条件のとおり | 1 年進める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-009 | AC-core-loop-009 | 年表の行と決定性（シミュレーション結合） | 受け入れ条件のとおり | 5 年進める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-010 | AC-core-loop-010 | 具合ごとの家のまわりの小物 | 受け入れ条件のとおり | 小物を選ぶ | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-011 | AC-core-loop-011 | 物の具合の年表の行の保存 | 受け入れ条件のとおり | 書いて読み戻す | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/SaveDataTests.cs` |
| TS-core-loop-013 | AC-core-loop-012 | 森林量の境の戻りの余裕 | 受け入れ条件のとおり | 具合を求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/RippleTests.cs` |
| TS-core-loop-012 | なし（見た目） | 村の地図で、具合の違いが見える | `game/` を Godot 4.7.2 で開く | 下の手順 | 下の手順のとおり | 手動 | — |

## 手動テストの手順

### TS-core-loop-012
1. Godot 4.7.2（.NET 版）で `game/project.godot` を開き、F5 でメインシーンを実行する。
2. 予言者の地域で「木 壊せ」を平時に下し、自動進行で何十年か進める。
   - 起動の引数で代えてもよい: `-- --iso-seed=7 --demo-jumps=1 --demo-teach=9:SYM_FIRE:Taboo:Avoid --demo-years=1` で、101 年に「地域 9 では火が絶えた」の行が出る（2026-12-06 に確かめた）。森の豊かな地域では「木 切り開く」を下しても木は「ふつう」までしか下がらず、行は出ない。
3. 年表に「木が乏しくなった」の行が、原因の教えとともに出ることを確かめる。木組みの家が建つ技術の地域なら、その後に建つ家がれんがの家（土の家）になることを確かめる。
4. 村の地図に寄り、その後に建った家のまわりに薪の山と皮を干す台が無いことを確かめる。
   - 起動の引数で代えてもよい: 上の引数に `--village=9 --village-zoom=1` を足すと、教えを下さない場合に比べて、家のそばの薪の山が消えている（2026-12-06 に確かめた。村に入るのは、ほかの確認用の引数を済ませた後）。
5. 出力パネルにエラー・警告が無いことを確かめる。

## 対象外
- 焚き火を囲む輪（集まる人の動き）は、この段では作っていない（plan の未決）。
