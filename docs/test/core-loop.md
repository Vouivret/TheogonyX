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
| TS-core-loop-014 | AC-core-loop-013 | 集いの火の絵の名前 | 受け入れ条件のとおり | 絵の名前を求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/GatheringFireTests.cs` |
| TS-core-loop-015 | AC-core-loop-014 | 表に無い時代と、集いの火の高さ | 受け入れ条件のとおり | 絵の名前と高さを求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/GatheringFireTests.cs` |
| TS-core-loop-016 | AC-core-loop-015 | 「集まる」日の行き先と、火が燃えているか | 受け入れ条件のとおり | 行き先を求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/GatheringFireTests.cs` |
| TS-core-loop-018 | AC-core-loop-016 | 夜に火を囲んで寝るか | 火の具合 | 寝る場所を求める | 受け入れ条件のとおり | 自動 | `tests/TheogonyX.Core.Tests/GatheringFireTests.cs` |
| TS-core-loop-017 | なし（見た目） | 集いの火が地図に出て、火の具合で姿と集まり方が変わる | `game/` を Godot 4.7.2 で開く | 下の手順 | 下の手順のとおり | 手動 | — |
| TS-core-loop-012 | なし（見た目） | 村の地図で、具合の違いが見える | `game/` を Godot 4.7.2 で開く | 下の手順 | 下の手順のとおり | 手動 | — |

## 手動テストの手順

### TS-core-loop-012
1. Godot 4.7.2（.NET 版）で `game/project.godot` を開き、F5 でメインシーンを実行する。
2. 予言者の地域で「木 壊せ」を平時に下し、自動進行で何十年か進める。
   - 起動の引数で代えてもよい: `-- --iso-seed=7 --demo-jumps=1 --demo-teach=9:SYM_FIRE:Taboo:Avoid --demo-years=1` で、101 年に「地域 9 では火が絶えた」の行が出る（2026-12-06 に確かめた）。森の豊かな地域では「木 切り開く」を下しても木は「ふつう」までしか下がらず、行は出ない。
3. 年表に「木が乏しくなった」の行が、原因の教えとともに出ることを確かめる。木組みの家が建つ技術の地域なら、その後に建つ家がれんがの家（土の家）になることを確かめる。例: `--iso-seed=7 --demo-jumps=3 --demo-teach=34:SYM_TREE:Destruction:Clear --demo-years=15 --village=34 --village-zoom=2 --village-at=50,150 --iso-clock=600` で、315 年に画面の真ん中にれんがの家が出る。`--demo-teach` を抜くと、同じ場所に木組みの家が出る（2026-12-08 に確かめた）。廃墟の上に建った家も種類の絵で描く（2026-12-08 から）ので、れんがの家かどうかを見分けられる。
4. 村の地図に寄り、その後に建った家のまわりに薪の山と皮を干す台が無いことを確かめる。
   - 起動の引数で代えてもよい: 上の引数に `--village=9 --village-zoom=1` を足すと、教えを下さない場合に比べて、家のそばの薪の山が消えている（2026-12-06 に確かめた。村に入るのは、ほかの確認用の引数を済ませた後）。
5. 出力パネルにエラー・警告が無いことを確かめる。

### TS-core-loop-017
1. 起動の引数 `-- --iso-seed=7 --demo-jumps=1 --demo-teach=9:SYM_FIRE:Worship:Revere --demo-years=1 --village=9 --village-zoom=2 --village-at=150,150` で起動し、村の真ん中に燃えている集いの火が、池でなく平らな地面の上に出ることを確かめる（2026-12-07 に確かめた）。
2. `--demo-teach=9:SYM_FIRE:Taboo:Avoid` に替えて起動し、火が消えた姿（仮の絵では灰色の薪）になることを確かめる（2026-12-07 に確かめた）。
3. 豊かな火の地域で「集まる」日の住人が火を囲んで輪になること、乏しい火の地域で火に寄らないことを確かめる（未確認。地域 9 は住人が 9 人で、集まる日の人が 1 人しか映らなかった）。
3b. 豊かな火の地域で、夜に住人みんなが集いの火を囲んで寝ることを確かめる（`--iso-clock=60`。2026-12-08 に、手順 1 の引数で地域 9 の 9 人が火を囲んで寝るのを確かめた。教えなし（ふつうの火）と `Taboo:Avoid`（乏しい火）では、火のまわりに人がおらず、家のそばで寝ていた）。
4. 夜に、燃えている集いの火のまわりが光り、昼は光らないことを確かめる（2026-12-07 に、地域 51 で `--iso-clock=60`（夜）と `--iso-clock=600`（昼）で確かめた）。
5. 時代ごとに、手描きふうの絵（`hearth_<時代>_lit` / `hearth_<時代>_out`）に替わることを確かめる（2026-12-07 に、シード 7 の地域 86（300 年、石器）・83（300 年、青銅器）・24（600 年、鉄器）・51（1200 年、中世）で、燃えている姿と消えた姿を確かめた）。火が家に重ならないこと。
6. 出力パネルにエラーが無いことを確かめる。

## 対象外
- なし（焚き火を囲む輪は、2026-12-07 に集いの火として作った。TS-core-loop-017）。
