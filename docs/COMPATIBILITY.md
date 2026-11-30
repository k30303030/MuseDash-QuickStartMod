# 6.9.0 兼容性与修复依据

验证基准为 Muse Dash 6.9.0、Unity 2019.4.41f1、MelonLoader 0.7.3/net6、Windows x64。1.0.12 的显示版本号只用于日志；必须满足 Windows x64 和以下全部 SHA-256：

| 文件 | SHA-256 |
|---|---|
| GameAssembly.dll | `A405ADA95A66986AFC1DAC95D109CF288A02483151B3298C57EF72223A073A29` |
| MuseDash_Data/il2cpp_data/Metadata/global-metadata.dat | `02E56108A578AA3EDDD5EBBC2BF15DA3D71B4743F95122DCE6BC44979C4C18ED` |
| UnityPlayer.dll | `F1C7F4F38D49533D2CC0DDA02A2779ED2DDA6EB9BF2818CA5AF6128CCEF2D2FC` |
| version.dll（MelonLoader 原生引导） | `0CE7A4E530C7F83F172A2C44AED45EEDB3BDCF06B83760F143A0FBA6885FA929` |
| MelonLoader/net6/MelonLoader.dll | `BDD43DC0F3893C208C95389B863AB61C967AE14204DA0DD8051647E754C8709B` |

## 不生效原因

6.9.0 启动日志显示 1.0.10 已加载，但在安装补丁前输出 `Disabled safely: Expected Muse Dash 6.8.0 x64; got 6.9.0.`。配置开关已开启。此次仅适配进歌曲的 Ready/Go 与角色入场，不修改独立的 IntroSkip。

## 6.9.0 重新核对

当前 Cpp2IL 方法图和互操作程序集确认：UI 第一个 Delay 保存至歌曲槽 `0x90`，第二个保存至人物槽 `0x88`；原回调仍调用 `StageBattleComponent.GameStart`，音频/谱面保留独立的 decimal 延迟。Ready 组件选择及提示音调用、角色协程等待与标志、活动场景标记注册表、精灵原生序列及暂停恢复路径均与既有适配相符。

`Battle/OnStageStart` 的 6.9.0 literal 为 `2520`，usage destination 为 `85304`，原生槽为 `0x3CB5998`；原生调用把该槽作为事件参数交给 `RegEvent`/`Invoke`。DOTween 的四个临时拦截入口及其参数仍匹配：Delay 与 AppendInterval 的浮点参数在 `xmm1`，AppendCallback 的对象参数在 `rdx`，Sequence 的 MethodInfo 位在 `rcx`。同一 Loader 哈希下 Direct attach/detach 仍转发到相同指针签名；是否实际安装并恢复入口字节须由本版本实机日志确认。运行时仍按签名解析，不加载分析 RVA。

以下保留旧版机制说明及 6.8.0 历史分析坐标，不应作为 6.9.0 地址使用。

## 判定标记资源证据

GameMain场景中的 `PnlReady/PnlReadyGo` 仅包含Ready字母与Go图形；上下标记位于独立的 `SceneSubControl.m_PointGameObject`。`HitPoints_01` 下是 `HitPointRoad/HitPointRoadIn`、`HitPointRoadOut` 和 `HitPointAir/HitPointAirIn`、`HitPointAirOut`，其 `HitPointSubControl.m_Animator` 绑定根控制器。

01–11普通场景复用 `HitPoints`，05使用 `HitPointsS05` 覆盖控制器。资源内定义 `Base Layer.in` 与 `Base Layer.standby`。in/in_s05长5秒，四条SpriteRenderer alpha在0到4.5秒均为0，第5秒非零；standby开始即非零并循环，附带原生OnBPMChangeSpeed。上述clip无AnimationEvent。路径CRC与两轨四个图形精确对应。

提前歌曲而不处理此独立动画，会留下透明入场窗口。1.0.6先验证当前场景、活动标记、控制器名称、两轨节点与standby状态，再仅对该Animator执行 `Play(standby,0,0)`、`Update(0)`。不强行激活父物体、不改颜色/速度、不改其他动画层。未知主题或隐藏标记不强制显示，等待到原启动窗口结束后执行原生歌曲回调。静态证据不能证明所有运行期冻结原因，完整显示结果仍需实机验收。

## 1.0.7 首次进入时序修正

1.0.6 将标记即时存在作为开场门控，且用活动场景识别 GameMain。首次叠加加载时，面板已属于 GameMain，但活动场景可能仍是 Loading/UI；标记也可能稍后创建。1.0.7 使用本次PnlBattle实例所属场景捕获开场，取消无关叠加场景通知的失效处理；标记在原歌曲等待窗口内每50ms限频重试，准备后采样standby并启动。原截止到期先判断，不再扫描，原歌曲回调只消费一次。探测异常保留回调直到截止，不丢弃本局启动；代次在原角色回调前固定，重入重开不能将旧任务续命。

## 1.0.8 多场景歌曲标记选择修正

《物凄いスペースシャトルでこいしが物凄いうた - Halozy》UID为55-2，各难度配置均使用scene_08。原生LoadScene在多场景谱面中逐个预载场景，InitSceneObject每次覆盖scene字段；get_scene只返回该字段，所以它可能指向关闭的scene_01。SceneSubControl.Init实际按SceneChangeController.curScene决定哪个场景创建标记，并将控制器登记在SceneSubCtrls。

当前修正版使用同一当前索引查询登记表，检查控制器活动状态和索引后再验证标记。不启动预载场景，不强制创建/激活标记，不修改场景切换事件。诊断前后日志与用户实测确认该曲从约5秒截止回退恢复为308ms内快速消费。特殊UID35-1的3.5秒标记创建分支不适用于55-2。

## 顺序与生命周期

```mermaid
flowchart TD
 A[SceneSubControl.Init实例化HitPoints] --> B[独立in动画: 前4.5秒透明]
 C[PnlBattle.GameStart] --> D{验证当前标记和控制器}
 D -->|尚未创建| E[原等待窗口内限频重试/到期原生启动]
 D -->|通过| F[采样标记standby可见状态]
 F --> G[原人物完成回调与入场协程]
 G --> H[原歌曲Delay到期排队]
 H --> I{角色激活且入场标志解除?}
 I -->|否| H
 I -->|是| J[消费一次原歌曲Action]
 J --> K[保留原生音频/谱面decimal延迟]
 L[重开/退出/死亡] --> M[代次变化: 旧任务失效]
```

原Ready组件选择、提示隐藏和延迟清理继续执行；其清理只关闭Ready提示，与独立标记无父子关系。人物加速补丁失败局部回滚，基础开场和暂停仍独立。失焦/暂停暂存已捕获开局，恢复后继续就绪检查；这避免丢失唯一歌曲回调。总开关改变对后续开局生效。

关键6.8.0原生RVA（仅分析）：PnlBattle.GameStart `0x588150`、歌曲回调 `0x58A2F0`、StageBattleComponent.GameStart `0x28907D0`、Ready.OnStageStart `0x28E0790`、Ready清理 `0x28E1680`、SceneSubControl.Init `0x28E2760`、人物两个MoveNext `0x8092C0`/`0x809120`。

## 1.0.9 精灵序列与事件证据

`ElfinCreate.PreWarm(0)` 注册 `Battle/OnStageStart`，`OnBattleStart` 执行后注销本订阅。metadata literal 2505、usage destination 84952、原生字符串槽 0x3C904F0 已核验；角色 AfterComeOut 协程通过 EventManager.Invoke 同步发布。PnlBattle UI 也订阅此事件，但其与精灵的回调先后未证明。实现让精灵记录跨 UI GameStart 保留，用独立战斗代次和实例身份清理，不依赖未知顺序。

精灵原生调用：Sequence → AppendInterval(2.5) → 激活 callback → AppendInterval(0.05) → Renderer callback。精确互操作签名为静态 `DOTween.Sequence()` 与 `TweenSettingsExtensions.AppendInterval(Sequence,float)`；分析 token 为 0x06000035/0x0600013E，RVA 为 0x1B6BD40/0x27F84E0。AppendCallback token 0x06000140、RVA 0x27F84A0。运行期仍只按类型和完整签名定位，Harmony 安装结果须在本版本启动日志中确认。

SkeletonMecanim 与 Animator 的资源绑定已检查：16 个控制器均与骨骼在同一个对象上；恶魔等精灵的容器根节点没有 Animator，因此使用原生 `m_SkeletonMecanim` 选择的活动子对象，检查子对象仍属于本局容器，不全局搜索或强行启用其他形态。

OnBattleStart RVA 0x2885C70；激活 callback 0xACD150 只激活 owner+0x18，显示 callback 0x2886400 只启用 owner+0x20 的 Renderer。16 个允许的控制器有 standby，13 个 Unity 入场 clip 无 AnimationEvent；霓虹蛋 Saya/Lin 无 in 状态。SkeletonMecanim.MecanimTranslator.ApplyAnimation 在 0x191B04A 调用 Spine.Animation.Apply，其 events 参数置零；不据此声称二进制 skel 无事件，不手动重复骨骼更新。

## 1.0.10 临时原生拦截

四个通用 Tween API 不再常驻 Harmony：Delay 仅在合格的 PnlBattle.GameStart 内启用，Sequence/AppendInterval/AppendCallback 仅在合格的 ElfinCreate.OnBattleStart 内启用。嵌套深度、精灵作用域栈和原回调顺序不变。finalizer 仅退出租约；安全 Update 边界且待办清空后撤销，优先在原歌曲 Action 之前完成。撤销逐目标比对入口 16 字节，单次核对四目标无本 MOD Harmony owner。

当前运行库不能反复使用 Harmony Patch/Unpatch：Il2CppDetourMethodPatcher.DetourTo 每次都生成桥接并加入静态缓存，空补丁仍保留桥接。MelonLoader NativeHook 的公开 Attach/Detach 还存在清空 trampoline 后再移除全局委托的顺序问题；普通 Attach 逐次抓 CLR 快照也会拖慢开局。

`ScopedNativeHook<T>` 在精确加载器哈希门控后缓存绑定 BootstrapInterop.NativeHookAttachDirect/NativeHookDetachDirect。它自己保存回调与 trampoline 根，不触碰运行库全局列表；回调地址只通过带明确 Cdecl 特性的 delegate 与 Marshal.GetFunctionPointerForDelegate 生成，从不把普通托管 MethodHandle 当作非托管入口。Windows x64 的三个 ABI 为 `pointer(methodInfo)`、`pointer(pointer,float,methodInfo)`、`pointer(pointer,pointer,methodInfo)`；对象转换只发生在有匹配开局作用域时。

安装失败在抑制原等待前回退，部分安装会逐项撤销；撤销失败会禁用新加速、保留委托根并报告，关机时再次尝试，避免正常游玩每帧无限重试。失败时不声称四个拦截已经消失，也不发布未通过实机恢复检查的候选。开局中主动卸载的原歌曲调度移交未实现，仍是明确边界。

## 复验

用 `tools/Inspect --map` 从当前Cpp2IL产物生成方法图，再运行：

```powershell
python -B tools/verify_native.py '游戏目录' '当前methods.json'
python -B tools/verify_hitpoints.py '游戏目录'
python -B tools/verify_elfins.py '游戏目录'
```

[测试记录](TESTING.md)区分静态证据、历史实机记录与未验证项目。仓库和发布包不提供原始游戏资源、加载器或互操作程序集。仅版本标签不同不需要适配；运行文件不匹配或无法验证时在补丁注册前停用，须重新核查。运行文件通过也不是对未来资源变化的保证，场景与资源探测仍保留。
