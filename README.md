# Instant Ready Go

一个让 **Muse Dash 更快开局**的小模组，减少开始关卡和暂停恢复时的等待，让反复练歌更方便。

## 有什么用？

- **更快开始打歌**：跳过普通关卡开头的 Ready / Go 提示和等待。
- **缩短入场时间**：加快角色与精灵的入场，减少重复练习时的等待。
- **更快恢复游戏**：跳过暂停后继续游戏的倒计时。
- **按需开启**：可以单独设置开场跳过、角色入场加速和暂停倒计时跳过。

歌曲前奏、谱面时间和你设置的音频偏移会保留，不会把歌曲本身快进。本模组不修改分数、排行榜或存档逻辑，也不是自动打歌工具。

> 教程、独立小游戏和愚人节等特殊玩法保留原来的流程。实际等待时间还取决于游戏加载和角色准备情况，并非所有关卡都能立即开始。

## 支持的版本

当前模组版本：**1.0.10**

| 项目 | 要求 |
| --- | --- |
| 游戏 | Muse Dash 6.8.0 |
| 系统 | Windows 64 位 |
| 模组加载器 | MelonLoader |

**其他版本暂不保证兼容。** 模组会检查游戏和加载器文件，不匹配时会自动停用，避免强行运行。即使版本号相同，文件不同也可能无法启用。

## 安装方法

1. 确认已安装上面列出的游戏与 MelonLoader 版本，并至少启动过一次游戏。
2. 完全退出游戏。
3. 准备好 `InstantReadyGo.dll`。普通玩家请使用作者提供的编译版；本源码仓库不包含 DLL，下载源码 ZIP 不能直接安装。
4. 将 `InstantReadyGo.dll` 放进游戏目录下的 `Mods` 文件夹。
5. 启动游戏，进入普通关卡体验。

目录示例：

```text
游戏目录/
├─ Mods/
│  └─ InstantReadyGo.dll
└─ UserData/
```

更新时，退出游戏后替换旧的 `InstantReadyGo.dll` 即可，不要同时保留多个版本。建议提前备份旧 DLL 和配置文件。

## 设置方法

加载模组后，可以在游戏目录的 `UserData/MelonPreferences.cfg` 中找到以下设置。建议退出游戏后再修改。

```toml
[InstantReadyGo]
Enabled = true
SkipStageIntro = true
SkipCharacterEntrance = true
SkipResumeCountdown = true
DebugLogging = false
```

`true` 表示开启，`false` 表示关闭。

| 设置 | 作用 |
| --- | --- |
| `Enabled` | 模组总开关 |
| `SkipStageIntro` | 跳过关卡开头的 Ready / Go 提示和等待 |
| `SkipCharacterEntrance` | 缩短角色与精灵入场时间，需要同时开启上面的开场跳过 |
| `SkipResumeCountdown` | 跳过暂停恢复倒计时 |
| `DebugLogging` | 输出详细日志，排查问题时再开启，平时保持关闭即可 |

想保留角色和精灵的正常入场，只需将 `SkipCharacterEntrance` 改为 `false`。

## 常见问题

### 安装后没有效果？

请先确认：

- DLL 放在游戏的 `Mods` 文件夹中，而不是源码目录或压缩包里。
- 游戏和 MelonLoader 版本符合要求。
- 配置中的总开关和对应功能已开启。
- 当前不是教程或特殊小游戏。

如果日志中出现 `Disabled safely`，表示模组因版本检查或其他兼容性检查未通过而停用。请保留日志用于反馈，不要删除检查代码强行运行。

### 为什么有时还是会等待？

模组需要等角色和关卡准备好后才会提前开始。如果条件不满足，会保留原来的开局流程。切到其他窗口或处于暂停状态时，也会等待你回到游戏并解除暂停。

### 能和其他模组一起用吗？

不保证所有组合都兼容，尤其是同样修改开场、角色入场或暂停流程的模组。遇到问题时，可以先只保留本模组测试。

### 怎么卸载？

退出游戏，删除 `Mods/InstantReadyGo.dll` 即可。需要恢复旧版时，换回之前备份的 DLL 和配置。


## 从源码编译（开发者）

普通玩家无需进行这一步。

需要 .NET 8 SDK、受支持版本的游戏，以及 MelonLoader 首次运行后生成的依赖文件。在源码根目录运行：

```powershell
.\build.ps1 -GameDir '你的游戏目录'
```

脚本会先运行离线测试，再将编译好的模组放入 `dist/`，不会自动安装或启动游戏。只需将其中的 `InstantReadyGo.dll` 复制到游戏 `Mods` 文件夹。

仅运行离线测试（不需要游戏文件）：

```powershell
dotnet run --project tests/InstantReadyGo.Tests -c Release
```

源码位于 `src/`，测试位于 `tests/`，可选分析工具位于 `tools/`。兼容性说明和测试记录见 [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md)、[docs/TESTING.md](docs/TESTING.md) 和 [docs/AUDIT.md](docs/AUDIT.md)。仓库不附带游戏文件或第三方依赖程序集。
