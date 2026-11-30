# 测试范围

## 1.0.12 / 运行文件校验

- 离线回归 **103/103**，Windows Release 构建零警告、零错误。
- 对 Muse Dash 6.9.0 已验证安装执行原生静态检查 **38/38**，包含五个 SHA-256、x64、两条 UI Delay、原歌曲回调及独立音频/谱面延迟，以及角色、Ready、精灵、标记和暂停恢复调用链。
- 直接调用发布 DLL 的兼容性入口：当前五个文件校验通过；在临时目录逐一模拟每个文件缺失或变更，均拒绝。版本字符串不再是校验入口的输入。
- 1.0.12 未做独立实机验收；本次没有修改开场和暂停钩子的实现。下方结果属于 1.0.11。

## 1.0.11 / Muse Dash 6.9.0 历史实机

- 现有十个 MOD 同时加载；在《Prism Fountain》首次进入与原生重开各一次，均缩短角色入场等待、抑制 Ready 图形与提示音，标记和精灵就绪，四个临时拦截入口恢复。每局原歌曲回调只运行一次，且未走回退。
- 一次暂停后继续走原生恢复路径，不创建倒计时协程。关闭总开关的对照中，原版 Ready 与角色入场重新出现。
- 未实测多场景切换、失焦恢复、教程与特殊模式、首音符和音频 offset 的定量对齐或实际补丁冲突触发。不能从编译或单曲测试推出所有模组组合均兼容。

## 本地复现

```powershell
dotnet run --project tests/InstantReadyGo.Tests -c Release
.\build.ps1 -GameDir '你的游戏目录'
```

离线测试不需要游戏文件。要复现原生与资源检查，请自备已验证游戏、MelonLoader 生成的 Cpp2IL 程序集，以及 Python 3.11+ 环境（安装 `pefile`、`capstone`、`UnityPy`）。在仓库根目录运行：

```powershell
$game = '你的游戏目录'
$dummy = Join-Path $game 'MelonLoader/Dependencies/Il2CppAssemblyGenerator/Cpp2IL/cpp2il_out'
dotnet build tools/Inspect/Inspect.csproj -c Release "-p:GameDir=$game"
New-Item -ItemType Directory -Force work | Out-Null
dotnet tools/Inspect/bin/Release/net8.0/Inspect.dll (Join-Path $dummy 'Assembly-CSharp.dll') --map > work/methods.json
python tools/verify_native.py $game work/methods.json
python tools/verify_hitpoints.py $game
python tools/verify_elfins.py $game
```

`work/` 和原始游戏、加载器文件均不纳入发布。
