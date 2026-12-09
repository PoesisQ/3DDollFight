# DollFight 项目交接

## 启动与重建

在 Windows 克隆 `main` 后，从仓库根目录运行以下命令。Git LFS 提供 Windows Player 和 Unity 二进制素材。

```powershell
git lfs install
git lfs pull
.\Play-DollFight-Unity.cmd -dollfightReplay
```

离线回放可直接体验标题页、选角、选场与对局。连接两台 Astra 后，不带参数运行同一启动器。单摄练习在 Unity 中打开 `Assets/AstraUnity/SingleCameraGame.unity`。双摄标定和桥接依赖见[体感操作说明](../使用说明.md)与[Astra 桥接说明](../integrations/astra-unity-bridge/README.md)。

重建使用 Unity **6000.3.27f2**、Windows Build Support 和 UniVRM **0.131.4**。运行 `Start-Unity.cmd` 准备依赖并打开编辑器，或者从 Unity Hub 打开 `unity/`。编辑器菜单 **DollFight → Build Windows Demo** 将构建写入 `outputs/arcade-select`。本机编辑器安装位置不同时，可设环境变量 `DOLLFIGHT_UNITY_EDITOR` 指向 `Unity.exe`。

## 游戏流程

1. 标题页按 Enter 或 Space 开始。
2. 为两位玩家选角并确认。确认时分别播报 Player One 和 Player Two，连续确认会按顺序播放。
3. 用 A / D 或左右方向键选场。Enter 开始对战，Esc 返回选角。
4. 对战中用 T 返回选角。真人报幕覆盖第一、第二和决胜回合以及 Fight。角色名和场地专名需另录。

| 场地 | ID |
| --- | --- |
| 雾港夜擂 | `underground` |
| 余烬钟楼 | `saint-maurice` |
| 风暴星台 | `cloud` |
| 临水土俵 | `dohyo` |
| 星盘石厅 | `orrery` |

五座场地的模型和预览图都在 Unity 工程内。余烬钟楼和风暴星台在缺少原始扫描时使用随仓库提供的场景模型。若需要扫描版观感，可按[地图恢复说明](map-assets.md)另行恢复扫描文件。

## 维护入口

| 功能 | 位置 |
| --- | --- |
| 选角与选场 | `DuelSelectionScreen.cs`、`StageCatalog.cs` |
| 场地模型与灯光 | `DuelArenaScenery.cs`、`DuelArtDirection.cs`、`StageCraftSet.cs` |
| 报幕与音乐切换 | `DuelSoundscape.cs` |
| 可再生成的场地模型 | [场地工具说明](../tools/stage_art/README.md) |
| 音频素材与署名 | [音乐](../unity/Assets/StreamingAssets/DollFight/BGM-CREDITS.txt) · [报幕](../unity/Assets/StreamingAssets/DollFight/ANNOUNCER-CREDITS.txt) · [音效](../unity/Assets/Resources/DollFight/Audio/SOURCES.md) |

音乐按标题页、选角色、选场地、对局切换。选角色使用重鼓版，选场地使用常规太鼓。音频、舞台模型和 Unity `.meta` 应一起提交。Windows 成品目录使用 `outputs/arcade-select`，临时录像、调试输出和试验构建留在本地。

## 复验

在 Unity Test Runner 的 EditMode 运行 `SelectionFlowTests`、`DuelMusicTests` 和 `DuelAnnouncerTests`。再从 Windows 启动器进入游戏，依次检查标题页、两位玩家连续确认、五张场地卡和开局报幕。改变默认场地或资源路径后，同时验证离线回放和双摄进入对局的路径。双摄捕捉与校准需要在有两台 Astra 的机器上验收。

交接构建通过 61 项 Unity EditMode 定向测试及 6 项场地模型测试。
