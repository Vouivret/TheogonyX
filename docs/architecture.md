# アーキテクチャ概要

システムの今の姿を書く。常に最新に書き換え、各項目から根拠のADRへリンクする。経緯はADRに任せ、ここには書かない。

> 現在あるのは、コアループ（ルーン 2 枚の神託の解釈 `WuxingInterpreter`・時代跳躍）、地表の判定と時間の進め方（`TimeControl`）、それを描く Godot のメインシーン（`game/scenes/main/`。仮の単色タイル・HUD・操作ボタン・昼夜の環境光・予言者）、予言者の依頼と神託（コアの `ProphetDreams`、画面の `DreamView`。PC の画面とスマホから、手札のルーンを 2 枚選んで神託を下す。神威を使い、短い間に重ねると歪みが起きる。使えるカードはコアの `OracleDeck`（山札・手札・捨札。[仕様書](domain/oracle-deck.md)）の手札だけ。[仕様書](domain/multiplayer.md)）である。コンパニオンとの通信（`CompanionHost`。HTTP で HTML/JS を配り、WebSocket でペアリング・画面の配信・神託の状態の送信と神託の受け付けを行う）と、コンパニオンの画面（`companion/`。映像・依頼の吹き出し・手札の欄）もある。セーブ・ロード（コアの `Persistence/` が形と検証、`SaveStore` が `user://save/world.json` の読み書き。[仕様書](domain/save-data.md)）もある。住人（コアの `ResidentSimulator` が 1 年ごとに欲求・体力・SAN 値・精神崩壊・死を計算し、`TimeControl` が文明の計算の後に呼ぶ。`ResidentView` が仮の人形と墓を描く。[仕様書](domain/agent-needs.md)）もある。星の年表（コアの `History` を `TimeControl` が持ち、ドグマ・住人の出来事・崩壊・再創生と、100 年ごとの章の終わりを積む。`HistoryView` が HUD の欄に出し、行の文は `ChronicleText` が組み立てる。[仕様書](domain/history.md)）もある。予言者の誤解（コアの `OracleProphecy` が LLM への頼みの文を組み立てて応答を検証し、Godot 側の `OracleView` がローカルの Ollama に頼んで吹き出しに出し、年表に添える。Ollama への通信は `OllamaClient` が受け持つ。[仕様書](domain/ai-presentation.md)）もある。歴史の神話化（コアの `MythChronicle` が章の神話の頼みの文を組み立てて応答を検証し、Godot 側の `MythView` が `OllamaClient` で頼んで年表の章の行に添える。応答の検証の共通部分は `AiText`。[仕様書](domain/ai-presentation.md)）もある。群衆（`GpuCrowd` が Compute Shader の `crowd_step.glsl` で計算して読み戻し、使えなければコアの `Crowd` が CPU で計算する。`PotentialField` は地表から作る力の場。`CrowdView` が `MultiMeshInstance2D` で点を描く。見た目だけ。乱数は [ADR 0004](adr/0004-crowd-counter-based-hash-random.md)。[仕様書](domain/crowd.md)）もある。開発用に、起動の引数 `-- --crowd-bench`（計測）・`-- --crowd-check`（GPU 版と CPU 版の突き合わせ）で、`WorldCore` がゲームの代わりに `game/scenes/bench/` のノードを動かす。

## 全体構成

```mermaid
flowchart LR
    subgraph PC["PCホスト（Godot 4 / C#）"]
        Game["game/<br>ノード・描画・入力・WebSocketサーバー"]
        Core["src/TheogonyX.Core<br>シミュレーション（Godot非依存）"]
        Data[("game/data<br>ゲームデータ定義")]
        Save[("セーブデータ<br>user://save/world.json")]
        Game --> Core
        Game --> Data
        Game --> Save
    end
    subgraph Mobile["モバイル（PWA）"]
        Companion["companion/<br>神託インターフェース（素の HTML/JS）"]
    end
    Companion <-- "WebSocket（同じLAN）" --> Game
```

## 主な処理の流れ

```mermaid
sequenceDiagram
    participant P as プレイヤー
    participant G as game/（Godot）
    participant C as Core
    P->>G: 手帳の字で文を組んで神託を下す（ScriptComposerView）
    G->>C: ProphetDreams.SpeakScript(文)
    C->>C: ScriptReader.Read（人が星の語順で読む）→ 危機の読みを付ける → Pronounce（教えを加え、神威を使う）
    C-->>G: 人の読みと教え（読めた組が無ければ教えなし）
    P->>G: 時代跳躍（N年）
    G->>C: TimeControl.Jump() → WorldSimulator.SimulateTimeSkip(WorldState, ドグマの一覧, N, WorldRules)
    C-->>G: 書き換えた WorldState
    G->>P: 環境の変化を描画
```

## 主な設計方針
| 方針 | 根拠 |
| :--- | :--- |
| シミュレーションを Godot 非依存の C# ライブラリに分け、xUnit でテストする | [ADR 0001](adr/0001-separate-core-library.md) |
| Godot プロジェクトを `game/` に置き、コアを `ProjectReference` で参照する | [ADR 0002](adr/0002-godot-project-in-game-dir.md) |
| 調整値はコードに書かず、ゲームデータ定義に置く | 未記録 |
| コンパニオンは同じLANの WebSocket でホストに接続する | 未記録 |
| 画面の配信は WebSocket のバイナリフレームで送り、先頭 2 バイトに種別とバージョンを置く | [ADR 0003](adr/0003-binary-frame-header.md) |

## 共通部品
新しく作る前に、ここにあるものを使う。共通部品を追加したら、この表にも追加する。

| 種類 | 置き場所 | 例 |
| :--- | :--- | :--- |
| UIのテーマ | `game/ui/theme/` | 色・余白・フォント（`main_theme.tres` を `project.godot` の `gui/theme/custom` に設定済み） |
| 翻訳ファイル | `game/locales/ui.csv` | 画面の文言（`ja`・`en`） |
| UIの共通シーン | `game/ui/common/` | （まだ無い） |
| 斜め見下ろしの地図の投影 | `src/TheogonyX.Core/IsoProjection.cs` | マスの位置と高さ → 画面の点、画面の点 → マス（手前を優先し、東西は輪）。斜め見下ろしの地図に置くもの（地形・建物・人・クリック）は、すべてこれを通す。地形のメッシュとシェーダーは、同じ式で頂点を作る |
| 村の地図の座標と地形 | `src/TheogonyX.Core/VillageProjection.cs`・`VillageTerrain.cs` | 本物の縮尺の村の地図の、マス ↔ 村の座標（m）↔ 画面の点と、シードから作る見た目だけの地形・水・草木。描画は `game/scenes/main/VillageView.cs`（地面は `VillageGround`、建物と人は `VillageActors`。入力は `CameraView` が受ける） |
| 窓の解像度の地図の配信 | `game/scenes/main/MapStream.cs` | 斜め見下ろしの地図と村の地図の真ん中の 16:9 を、スマホへ配る大きさに縮める |
| 村の地図の家のばらつき | `src/TheogonyX.Core/VillageHouseLook.cs` | 星のシードと建物の番号から、家の絵の番号・反転・大きさ・色味と、まわりの小物の種類と位置を決める（見た目だけ） |
| 村の印 | `src/TheogonyX.Core/VillageMarks.cs` | 地域の地図に出す、地域ごとの村の印（家の数と位置）を、建物と廃墟から求める |
| 斜め見下ろしの地図の村の印・予言者の印・墓などの層 | `game/scenes/main/IsoActorView.cs` | 地域の地図に村の印と予言者の印を置き、今の地図の墓・焚き火・読みの跡を写して置く（位置は `IsoProjection`、高さは `IsoTerrain`、光と影は `IsoSun`）。碑のクリックと、吹き出しの位置（`HudLayout.Iso`。村の地図では `VillageView`）も受け持つ |
| 斜め見下ろしの地図の手描きふうの絵 | `game/scenes/main/IsoArt.cs` | `assets/iso/<名前>.png` と `.asset.json`（足元の基準点とマスの大きさ）を読む。建物・住人・予言者は `IsoActorView` が、木・岩・切り株・氷の塊は `IsoPropArt` の 1 枚にまとめた絵が使う |

## ディレクトリと責務
| ディレクトリ | 責務 |
| :--- | :--- |
| `src/TheogonyX.Core/` | モデル・神託の解釈・ドグマ・時代跳躍・セーブ形式・通信メッセージの型。Godot に依存しない |
| `tests/TheogonyX.Core.Tests/` | コアの自動テスト（xUnit） |
| `game/` | Godot プロジェクト（`project.godot`）。シーン・描画・入力・ファイル入出力・WebSocket サーバー |
| `game/data/` | ゲームデータ定義（`symbols.json`・`rules.json`）と、設定（`companion.json`・`save.json`）と、それをコアの定義（`DreamRules`・`WorldRules`・`TerrainRules`・`AmbienceRules` など）に変換する `GameDataLoader` |
| `game/scenes/` | シーンとそのスクリプト（シーンごとにディレクトリを分ける） |
| `game/locales/` | 翻訳ファイル |
| `companion/` | モバイルのコンパニオン（素の HTML/JS） |
| `docs/protocol/` | ホストとコンパニオンの通信の契約 |
