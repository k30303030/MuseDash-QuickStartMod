using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.Runtime;
using HarmonyLib;
using Il2Cpp;
using Il2CppAssets.Scripts.Database;
using Il2CppAssets.Scripts.GameCore.Managers;
using Il2CppAssets.Scripts.PeroTools.Commons;
using Il2CppAssets.Scripts.UI.GameMain;
using Il2CppAssets.Scripts.UI.Panels;
using Il2CppDG.Tweening;
using Il2CppFormulaBase;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InstantReadyGo.Core;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: MelonInfo(typeof(InstantReadyGo.Main), "Instant Ready Go", "1.0.12", "InstantReadyGo")]
[assembly: MelonGame("PeroPeroGames", "MuseDash")]

namespace InstantReadyGo;

public sealed class Main : MelonMod {
  internal static Main? Instance;
  private readonly DeferredOnce<ResumeJob> resume = new();
  private readonly IntroStartGate<IntroJob> intro = new();
  private bool stageIntroPrepared;
  private readonly IntroProbeThrottle markerProbe = new(0.05f);
  private IntroScope? introScope;
  private sealed class IntroJob {
    internal IntroJob(PnlBattle panel, StageBattleComponent stage, Il2CppSystem.Action action, float fallbackAt) {
      Panel = panel;
      Stage = stage;
      Action = action;
      FallbackAt = fallbackAt;
    }
    internal PnlBattle Panel { get; }
    internal StageBattleComponent Stage { get; }
    internal Il2CppSystem.Action Action { get; }
    internal float FallbackAt { get; }
    internal bool CharacterReady;
    internal bool MarkerProbeWarningLogged;
    internal bool CharacterProbeWarningLogged;
    internal bool ReadinessWarningLogged;
    internal string MarkerReason = "not probed";
  }
  private sealed record IntroScope(PnlBattle Panel, StageBattleComponent Stage, long Generation);
  private readonly List<MethodBase> introTargets = new();
  private readonly List<MethodBase> resumeTargets = new();
  private HarmonyLib.Harmony? patcher;
  private MelonPreferences_Entry<bool> enabled = null!;
  private MelonPreferences_Entry<bool> skipIntro = null!;
  private MelonPreferences_Entry<bool> skipEntrance = null!;
  private MelonPreferences_Entry<bool> skipResume = null!;
  private MelonPreferences_Entry<bool> debug = null!;
  private bool compatible;
  private bool introAvailable;
  private bool entranceSkipAvailable = true;
  private bool resumeAvailable;
  private int introDelayDepth;
  private int introDelayCalls;
  private int introDelayBypass;
  private PnlBattle? introPanel;
  private Il2CppSystem.Action? introSongAction;
  private float introSongDelay;
  private readonly Dictionary<IntPtr, ReadyScope> readyScopes = new();
  private readonly Dictionary<IntPtr, ElfinPending> elfinPending = new();
  private readonly IntroProbeThrottle elfinProbe = new(0.05f);
  private readonly Stack<ElfinStartFrame> elfinStartFrames = new();
  private readonly List<MethodBase> elfinTargets = new();
  private MethodBase? appendIntervalTarget;
  private MethodBase? sequenceTarget;
  private MethodBase? appendCallbackTarget;
  private ScopedHookLifetime? delayHooks;
  private ScopedHookLifetime? elfinHooks;
  private ScopedNativeHook<PointerFloatCall>? nativeDelay;
  private ScopedNativeHook<SequenceCall>? nativeSequence;
  private ScopedNativeHook<PointerFloatCall>? nativeInterval;
  private ScopedNativeHook<PointerPairCall>? nativeAppendCallback;
  private readonly List<MethodBase> transientTargets = new();
  private int nativeTweenDepth;
  private static Main? failedCleanupAnchor;
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate IntPtr SequenceCall(IntPtr methodInfo);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate IntPtr PointerFloatCall(IntPtr value, float interval, IntPtr methodInfo);
  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  private delegate IntPtr PointerPairCall(IntPtr sequence, IntPtr callback, IntPtr methodInfo);
  private bool elfinSkipAvailable;
  private readonly ElfinBattleGate elfinBattle = new();
  private long elfinGeneration => elfinBattle.Generation;
  private bool elfinWarningLogged;

  private sealed record IntroDelayState(int Depth, int Calls, int Bypass, PnlBattle? Panel,
    Il2CppSystem.Action? SongAction, float SongDelay);
  private sealed record ResumeJob(Pnl321 Panel, StageBattleComponent Stage);
  private sealed record ElfinPending(ElfinCreate Owner, IntPtr ObjectPointer, IntPtr SequencePointer, ElfinIntroGate Gate);
  private sealed record ElfinStartState(ElfinStartFrame Frame, int Depth);
  private sealed class ElfinStartFrame(ElfinCreate owner, bool eligible, long generation) {
    internal ElfinCreate Owner { get; } = owner;
    internal long Generation { get; } = generation;
    internal ElfinSequenceScope Scope { get; } = new(eligible);
    internal bool CallbackBypass;
    internal bool DisplayCallbackInstalled;
    internal bool HooksEntered;
  }
  internal sealed class ReadyScope {
    internal PnlReadyToggle Panel = null!;
    internal PnlReadyComps? Comp;
    internal string? Name;
    internal AudioClip? Clip;
    internal bool Changed;
  }

  private Settings Settings => new(enabled.Value, skipIntro.Value, skipResume.Value);
  private static StageBattleComponent Stage => Singleton<StageBattleComponent>.instance;

  private BattleContext Context(PnlBattle? owner = null) {
    // First entry uses additive loading: the active scene may still be Loading/UISystem.
    // The battle panel's owning scene is the stable context for both first entry and restart.
    var panel = owner ?? PnlBattle.instance;
    var gameScene = panel != null && panel && IntroStartPolicy.BattleScene(panel.gameObject.scene.name);
    if (!compatible || !gameScene) return new(false, false, false, false, false, false);
    var db = GlobalDataBase.dbBattleStage;
    if (db == null) return new(false, true, false, false, false, false);
    // Exclude the April-Fools modes too: they use some normal battle classes but different rules.
    return new(true, true, db.isTutorial, BattleHelper.isFool, Application.isFocused, Stage.isDead);
  }

  private bool CanIntro() {
    if (!introAvailable || !SkipPolicy.Intro(Settings, Context())) return false;
    return true;
  }
  private bool HasCurrentIntroScope() => introScope is { } scope &&
    scope.Generation == intro.Generation && scope.Panel && scope.Panel.gameObject.scene.name == "GameMain" &&
    scope.Stage.Pointer == Stage.Pointer && !scope.Stage.isDead;
  private void BeginIntroScope() {
    introScope = null;
    stageIntroPrepared = false;
    markerProbe.Reset();
  }
  private bool IntroScopeAllowsSkip() {
    if (!introAvailable || !enabled.Value || !skipIntro.Value) return false;
    if (HasCurrentIntroScope()) return true;
    return SkipPolicy.Intro(Settings, Context());
  }
  private bool CanResume() => resumeAvailable && SkipPolicy.Resume(Settings, Context());

  public override void OnInitializeMelon() {
    Instance = this;
    var category = MelonPreferences.CreateCategory("InstantReadyGo");
    enabled = category.CreateEntry("Enabled", true);
    skipIntro = category.CreateEntry("SkipStageIntro", true);
    skipEntrance = category.CreateEntry("SkipCharacterEntrance", true);
    skipResume = category.CreateEntry("SkipResumeCountdown", true);
    debug = category.CreateEntry("DebugLogging", false);
    try {
      string gameVersion = Application.version;
      Compatibility.Validate(Path.GetDirectoryName(Application.dataPath)!);
      if (gameVersion != GameBuildPolicy.ReferenceVersion)
        LoggerInstance.Msg($"Muse Dash reports {gameVersion}; the runtime files match the verified {GameBuildPolicy.ReferenceVersion} build.");
      patcher = new HarmonyLib.Harmony(Compatibility.HarmonyId);
      InitializeLifecycle();
      compatible = true;
      elfinSkipAvailable = InitializeElfinSkip();
      introAvailable = InitializeIntro();
      resumeAvailable = InitializeResume();
      LoggerInstance.Msg($"{gameVersion} file verification passed. Intro={introAvailable}, Resume={resumeAvailable}, ElfinSkip={elfinSkipAvailable}. Music timing is unchanged.");
    } catch (Exception ex) {
      compatible = introAvailable = resumeAvailable = false;
      Unpatch();
      Warn($"Disabled safely: {ex.Message}");
    }
  }

  private void InitializeLifecycle() {
    // Lifecycle hooks observe the original flow; none replaces gameplay logic.
    Patch(Target(typeof(StageBattleComponent), "GameRestart", Type.EmptyTypes), nameof(InvalidatePrefix));
    Patch(Target(typeof(StageBattleComponent), "InitGame", Type.EmptyTypes), nameof(InvalidatePrefix));
    Patch(Target(typeof(StageBattleComponent), "Exit", typeof(string), typeof(Il2CppSystem.Action), typeof(bool)), nameof(InvalidatePrefix));
    Patch(Target(typeof(StageBattleComponent), "Dead", Type.EmptyTypes), nameof(InvalidatePrefix));
    Patch(Target(typeof(StageBattleComponent), "End", Type.EmptyTypes), nameof(InvalidatePrefix));
    Patch(Target(typeof(StageBattleComponent), "Pause", typeof(bool)), nameof(PausePrefix));
    Patch(Target(typeof(GameMainPnlPause), "Show", Type.EmptyTypes), nameof(PausePrefix));
    Patch(Target(typeof(StageBattleComponent), "OnFocusChangePauseGame", Type.EmptyTypes),
      nameof(FocusLostPrefix), nameof(FocusLostPostfix));
  }

  private bool InitializeIntro() {
    var patched = new List<MethodBase>();
    var enabled = false;
    var initialized = FeatureInitializer.Try(() => {
      var battleStart = Target(typeof(PnlBattle), "GameStart", Type.EmptyTypes);
      var nativeStart = Target(typeof(StageBattleComponent), "GameStart", Type.EmptyTypes);
      var battleStartCallback = Target(typeof(PnlBattle), "_GameStart_b__49_0", Type.EmptyTypes);
      var tweenDelay = Target(typeof(DOTweenUtils), "Delay", typeof(Il2CppSystem.Action), typeof(float));
      var readyStageStart = Target(typeof(PnlReadyToggle), "OnStageStart",
        typeof(Il2CppSystem.Object), typeof(Il2CppSystem.Object),
        typeof(Il2CppReferenceArray<Il2CppSystem.Object>));
      var readyPlay = Target(typeof(PnlReadyToggle), "PlayReadyGo", Type.EmptyTypes);
      var readySelect = Target(typeof(PnlReadyToggle), "SetCurReadyComp", Type.EmptyTypes);
      introTargets.Clear();
      introTargets.AddRange([battleStart, nativeStart, battleStartCallback, tweenDelay, readyStageStart,
        readyPlay, readySelect]);
      if (Compatibility.Conflicts(introTargets, Warn)) return;

      nativeDelay = new(tweenDelay, NativeDelay);
      delayHooks = new([new(nativeDelay.Install, nativeDelay.Remove)], ex => {
        introAvailable = false;
        Warn($"Intro temporary hook failed; native timing retained where not captured: {ex.Message}");
      });
      transientTargets.Add(tweenDelay);
      PatchFeature(patched, battleStart, nameof(IntroPrefix), finalizer: nameof(IntroFinalizer));
      PatchFeature(patched, readyStageStart, nameof(ReadyPrefix), finalizer: nameof(ReadyFinalizer));
      PatchFeature(patched, readyPlay, nameof(ReadyPrefix), finalizer: nameof(ReadyFinalizer));
      PatchFeature(patched, readySelect, postfix: nameof(ReadySelectedPostfix));
      InitializeEntrance();
      enabled = true;
    }, ex => {
      RollbackFeature(patched, "Intro");
      introTargets.Clear();
      Warn($"Intro disabled: {ex.Message}");
    });
    return initialized && enabled;
  }

  private void InitializeEntrance() {
    var patched = new List<MethodBase>();
    entranceSkipAvailable = FeatureInitializer.Try(() => {
      var targets = new[] {
        Target(Nested(typeof(AbstractGirlManager), "_ComeOutFinished_d__54"), "MoveNext", Type.EmptyTypes),
        Target(Nested(typeof(AbstractGirlManager), "_AfterComeOut_d__55"), "MoveNext", Type.EmptyTypes)
      };
      if (Compatibility.Conflicts(targets, Warn)) throw new InvalidOperationException("Character entrance patch conflict.");
      foreach (var target in targets) {
        PatchFeature(patched, target, postfix: nameof(EntranceWaitPostfix));
        introTargets.Add(target);
      }
    }, ex => {
      RollbackFeature(patched, "Entrance");
      foreach (var target in patched) introTargets.Remove(target);
      Warn($"Character entrance skip unavailable; preserving role-to-song gap: {ex.Message}");
    });
  }

  private bool InitializeElfinSkip() {
    var patched = new List<MethodBase>();
    var initialized = false;
    var result = FeatureInitializer.Try(() => {
      var elfinStart = Target(typeof(ElfinCreate), "OnBattleStart",
        typeof(Il2CppSystem.Object), typeof(Il2CppSystem.Object),
        typeof(Il2CppReferenceArray<Il2CppSystem.Object>));
      var makeVisible = Target(typeof(ElfinCreate), "_OnBattleStart_b__4_1", Type.EmptyTypes);
      sequenceTarget = ElfinIntro.SequenceTarget();
      appendIntervalTarget = ElfinIntro.AppendIntervalTarget();
      appendCallbackTarget = ElfinIntro.AppendCallbackTarget();
      elfinTargets.Clear();
      elfinTargets.AddRange([elfinStart, sequenceTarget, appendIntervalTarget, appendCallbackTarget, makeVisible]);
      if (Compatibility.Conflicts(elfinTargets, Warn)) throw new InvalidOperationException("Elfin entrance patch conflict.");
      nativeSequence = new(sequenceTarget, NativeSequence);
      nativeInterval = new(appendIntervalTarget, NativeInterval);
      nativeAppendCallback = new(appendCallbackTarget, NativeAppendCallback);
      elfinHooks = new([
        new(nativeSequence.Install, nativeSequence.Remove),
        new(nativeInterval.Install, nativeInterval.Remove),
        new(nativeAppendCallback.Install, nativeAppendCallback.Remove)
      ], ex => {
        elfinSkipAvailable = false;
        WarnOnceElfin($"Elfin temporary hooks failed; native animation retained: {ex.Message}");
      });
      transientTargets.AddRange([sequenceTarget, appendIntervalTarget, appendCallbackTarget]);
      PatchFeature(patched, elfinStart, nameof(ElfinStartPrefix), finalizer: nameof(ElfinStartFinalizer));
      initialized = true;
    }, ex => {
      RollbackFeature(patched, "Elfin entrance");
      elfinTargets.Clear();
      appendIntervalTarget = sequenceTarget = appendCallbackTarget = null;
      Warn($"Elfin entrance skip unavailable; preserving original animation: {ex.Message}");
    });
    return result && initialized;
  }

  private bool CanSkipEntrance() => ElfinIntroPolicy.Eligible(Settings, Context(), skipEntrance.Value,
    introAvailable, entranceSkipAvailable, elfinSkipAvailable);

  private bool InitializeResume() {
    var patched = new List<MethodBase>();
    var enabled = false;
    var initialized = FeatureInitializer.Try(() => {
      var countdownEnable = Target(typeof(Pnl321), "OnEnable", Type.EmptyTypes);
      var countdownResume = Target(typeof(Pnl321), "Resume", Type.EmptyTypes);
      var countdownDisable = Target(typeof(Pnl321), "OnDisable", Type.EmptyTypes);
      var nativeResume = Target(typeof(StageBattleComponent), "Resume", typeof(bool));

      resumeTargets.Clear();
      resumeTargets.AddRange([countdownEnable, countdownResume, countdownDisable, nativeResume]);
      if (Compatibility.Conflicts(resumeTargets, Warn)) return;

      PatchFeature(patched, countdownEnable, nameof(CountdownPrefix));
      PatchFeature(patched, countdownDisable, nameof(CountdownDisabled));
      enabled = true;
    }, ex => {
      RollbackFeature(patched, "Resume");
      resumeTargets.Clear();
      Warn($"Resume disabled: {ex.Message}");
    });
    return initialized && enabled;
  }

  private static MethodInfo Target(Type type, string name, params Type[] parameterTypes) =>
    ExactMethodResolver.Require(type, name, parameterTypes);

  private static Type Nested(Type parent, string name) =>
    parent.GetNestedType(name, BindingFlags.Public | BindingFlags.NonPublic) ??
    throw new MissingMemberException($"{parent.FullName}+{name}");

  private static MethodInfo Hook(string name) =>
    AccessTools.Method(typeof(Main), name) ?? throw new MissingMethodException(typeof(Main).FullName, name);

  private void Patch(MethodBase target, string? prefix = null, string? postfix = null, string? finalizer = null) {
    HarmonyMethod? HookOrNull(string? name) => name == null ? null : new HarmonyMethod(Hook(name));
    patcher!.Patch(target, HookOrNull(prefix), HookOrNull(postfix), finalizer: HookOrNull(finalizer));
  }

  private void PatchFeature(List<MethodBase> patched, MethodBase target,
      string? prefix = null, string? postfix = null, string? finalizer = null) {
    patched.Add(target); // Include the target in rollback even if Harmony throws after partially applying it.
    Patch(target, prefix, postfix, finalizer);
  }

  private void RollbackFeature(IEnumerable<MethodBase> patched, string feature) {
    foreach (var target in patched) {
      try { patcher?.Unpatch(target, HarmonyPatchType.All, Compatibility.HarmonyId); }
      catch (Exception ex) { Warn($"{feature} rollback could not unpatch {target.DeclaringType?.FullName}.{target.Name}: {ex.Message}"); }
    }
  }

  private bool CanRetireTweenHooks => nativeTweenDepth == 0 && introDelayDepth == 0 &&
    elfinStartFrames.Count == 0 && !intro.HasPending && !resume.HasPending && elfinPending.Count == 0;

  private void RetireTweenHooks() {
    if (delayHooks?.RetirementRequested != true && elfinHooks?.RetirementRequested != true) return;
    if (!CanRetireTweenHooks) return;
    try {
      bool retired = false;
      if (delayHooks?.RetirementRequested == true) retired |= delayHooks.TryRetire(true);
      if (elfinHooks?.RetirementRequested == true) retired |= elfinHooks.TryRetire(true);
      if (!retired) return;
      if (delayHooks?.HasInstalled == true || elfinHooks?.HasInstalled == true) {
        Warn("Temporary hook removal incomplete; remaining native callbacks stay rooted and inert.");
        return;
      }
      // One check per startup retirement, never a gameplay polling operation.
      foreach (var target in transientTargets) {
        if (HarmonyLib.Harmony.GetPatchInfo(target)?.Owners.Contains(Compatibility.HarmonyId) == true)
          throw new InvalidOperationException($"Unexpected persistent Harmony hook: {target.Name}.");
      }
      Trace("Startup tween hooks retired; native entry bytes restored; no own Harmony hooks on the four tween targets.");
    } catch (Exception ex) {
      introAvailable = elfinSkipAvailable = false;
      Warn($"Temporary hook retirement failed; captured song remains owned by its gate: {ex.Message}");
    }
  }

  private IntPtr NativeDelay(IntPtr action, float delay, IntPtr methodInfo) {
    nativeTweenDepth++;
    try {
      if (compatible && introDelayDepth > 0 && introDelayBypass == 0 && action != IntPtr.Zero) {
        Sequence? result = null;
        try {
          if (!IntroDelayPrefix(Il2CppObjectPool.Get<Il2CppSystem.Action>(action), delay, ref result))
            return result?.Pointer ?? IntPtr.Zero;
        } catch (Exception ex) {
          var job = intro.Pending;
          if (job != null) {
            intro.PreserveForFallback();
            if (!job.ReadinessWarningLogged) {
              job.ReadinessWarningLogged = true;
              WarnFromNative($"Intro scheduling failed; retained song will use deadline fallback: {ex.Message}");
            }
            return IntPtr.Zero;
          }
          WarnFromNative($"Intro delay interception failed before capture; native delay retained: {ex.Message}");
        }
      }
      return nativeDelay!.Original(action, delay, methodInfo);
    } catch (Exception ex) {
      intro.PreserveForFallback();
      WarnFromNative($"Native intro delay failed: {ex.Message}");
      return IntPtr.Zero;
    } finally { nativeTweenDepth--; }
  }

  private IntPtr NativeSequence(IntPtr methodInfo) {
    nativeTweenDepth++;
    try {
      var result = nativeSequence!.Original(methodInfo);
      if (compatible && result != IntPtr.Zero && elfinStartFrames.Count > 0) {
        try { ElfinSequencePostfix(Il2CppObjectPool.Get<Sequence>(result)); }
        catch (Exception ex) { elfinBattle.Fail(); WarnFromNative($"Elfin sequence observation failed: {ex.Message}", true); }
      }
      return result;
    } catch (Exception ex) {
      elfinBattle.Fail();
      WarnFromNative($"Native sequence failed: {ex.Message}", true);
      return IntPtr.Zero;
    } finally { nativeTweenDepth--; }
  }

  private IntPtr NativeInterval(IntPtr sequence, float interval, IntPtr methodInfo) {
    nativeTweenDepth++;
    try {
      if (compatible && sequence != IntPtr.Zero && elfinStartFrames.Count > 0) {
        try { ElfinIntervalPrefix(Il2CppObjectPool.Get<Sequence>(sequence), ref interval); }
        catch (Exception ex) { elfinBattle.Fail(); WarnFromNative($"Elfin interval observation failed: {ex.Message}", true); }
      }
      return nativeInterval!.Original(sequence, interval, methodInfo);
    } catch (Exception ex) {
      elfinBattle.Fail();
      WarnFromNative($"Native interval failed: {ex.Message}", true);
      return IntPtr.Zero;
    } finally { nativeTweenDepth--; }
  }

  private IntPtr NativeAppendCallback(IntPtr sequence, IntPtr callback, IntPtr methodInfo) {
    nativeTweenDepth++;
    try {
      var result = nativeAppendCallback!.Original(sequence, callback, methodInfo);
      if (compatible && sequence != IntPtr.Zero && elfinStartFrames.Count > 0) {
        try { ElfinAppendCallbackPostfix(Il2CppObjectPool.Get<Sequence>(sequence)); }
        catch (Exception ex) { elfinBattle.Fail(); WarnFromNative($"Elfin callback observation failed: {ex.Message}", true); }
      }
      return result;
    } catch (Exception ex) {
      elfinBattle.Fail();
      WarnFromNative($"Native callback append failed: {ex.Message}", true);
      return IntPtr.Zero;
    } finally { nativeTweenDepth--; }
  }

  private void WarnFromNative(string text, bool elfin = false) {
    try { if (elfin) WarnOnceElfin(text); else Warn(text); }
    catch { /* A logger failure must not escape a reverse native callback. */ }
  }

  private void Warn(string text) => LoggerInstance.Warning(text);
  private void Trace(string text) { if (debug.Value) LoggerInstance.Msg(text); }

  public override void OnUpdate() {
    RetireTweenHooks();
    if (!compatible || (!resume.HasPending && !intro.HasPending && elfinPending.Count == 0)) return;
    try { RunElfinReadiness(); }
    catch (Exception ex) { WarnOnceElfin($"Elfin readiness probe failed; native animation continues: {ex.Message}"); }
    try { RunIntro(); }
    catch (Exception ex) {
      var job = intro.Pending;
      if (job != null) {
        // The original Delay was suppressed. Keep its only Action until the safe deadline fallback.
        intro.PreserveForFallback();
        if (!job.ReadinessWarningLogged) {
          job.ReadinessWarningLogged = true;
          Warn($"Intro readiness failed; retaining captured song for deadline fallback: {ex.Message}");
        }
      } else {
        // Take consumed the job before invoking native code. Never retry an Action that threw.
        introAvailable = false;
        Warn($"Intro callback failed after consumption; not retrying: {ex}");
      }
    }
    if (!resume.HasPending) return;
    try {
      if (!Application.isFocused) {
        CancelResume(reopenPause: true);
        return;
      }
      RunResume();
    } catch (Exception ex) {
      resumeAvailable = false;
      CancelResume(reopenPause: true);
      Warn($"Resume skipping disabled after error: {ex}");
    }
  }

  private void RunElfinReadiness() {
    if (elfinPending.Count == 0 || !elfinProbe.TryAcquire(Time.realtimeSinceStartup)) return;
    foreach (var pair in elfinPending.ToArray()) {
      var pending = pair.Value;
      var gate = pending.Gate;
      if (gate.Expired(Time.realtimeSinceStartup) || !pending.Owner ||
          !pending.Owner.m_ElfinObject ||
          !gate.Matches(elfinGeneration, pending.Owner.Pointer, pending.Owner.m_ElfinObject.Pointer)) {
        elfinBattle.Fail();
        gate.Invalidate();
        elfinPending.Remove(pair.Key);
        continue;
      }
      if (!Application.isFocused || Stage.isPause) continue;
      if (gate.TryComplete(Time.frameCount)) {
        Trace($"Elfin ready after native skeleton frame: owner={pair.Key}, generation={elfinGeneration}.");
        elfinPending.Remove(pair.Key);
        continue;
      }
      if (!gate.CanPrepare(elfinGeneration, pending.Owner.Pointer, pending.ObjectPointer,
          Time.realtimeSinceStartup, Application.isFocused, Stage.isPause)) continue;
      try {
        if (ElfinIntro.TryPrepare(pending.Owner, Trace, out var reason)) {
          gate.MarkPrepared(Time.frameCount);
          Trace($"Elfin standby prepared once: {reason}.");
        } else Trace($"Elfin readiness pending: {reason}.");
      } catch (Exception ex) {
        WarnOnceElfin($"Elfin readiness probe failed; retaining native animation: {ex.Message}");
      }
    }
  }

  private void RunIntro() {
    var job = intro.Pending;
    if (job == null) return;
    if (!job.Panel || job.Panel.gameObject.scene.name != "GameMain" ||
        job.Stage.Pointer != Stage.Pointer || job.Stage.isDead || job.Stage.isInGame) {
      intro.Invalidate();
      return;
    }
    // A captured callback remains pending through focus loss and pause; the original deadline
    // selects the native timing fallback, but execution still waits for focus and unpause.
    var fallback = Time.realtimeSinceStartup >= job.FallbackAt;
    if (!fallback && !intro.IsFallbackOnly && markerProbe.TryAcquire(Time.realtimeSinceStartup)) {
      if (!stageIntroPrepared) {
        try { stageIntroPrepared = HitPointIntro.TryPrepare(Trace, out job.MarkerReason); }
        catch (Exception ex) {
          if (!job.MarkerProbeWarningLogged) {
            job.MarkerProbeWarningLogged = true;
            Warn($"Hit marker readiness probe failed; retrying until the original start deadline: {ex.Message}");
          }
        }
      }
      job.CharacterReady = false;
      try {
        var girl = GlobalManagers.girlManager;
        job.CharacterReady = girl != null && IntroStartPolicy.Ready(true, true, job.Stage.isPause,
          job.Stage.isInGame, job.Stage.isDead, girl.girl && girl.girl.activeInHierarchy,
          girl.IsCommingOut);
      } catch (Exception ex) {
        if (!job.CharacterProbeWarningLogged) {
          job.CharacterProbeWarningLogged = true;
          Warn($"Character readiness probe failed; retrying until the original start deadline: {ex.Message}");
        }
      }
    }
    var characterAndElfinReady = job.CharacterReady && elfinBattle.Ready(elfinPending.Count);
    if (!IntroStartPolicy.CanStart(stageIntroPrepared, characterAndElfinReady, intro.IsFastPathReady,
        Time.realtimeSinceStartup >= job.FallbackAt, Application.isFocused, job.Stage.isPause)) return;
    if (Time.realtimeSinceStartup >= job.FallbackAt && (!stageIntroPrepared || !job.CharacterReady))
      Warn($"Intro readiness exceeded original start time; executing retained native song callback once. markers={stageIntroPrepared}, character={job.CharacterReady}, fast={intro.IsFastPathReady}, focused={Application.isFocused}, paused={job.Stage.isPause}, markerReason=[{job.MarkerReason}].");
    if (intro.Take(Time.frameCount, Time.realtimeSinceStartup, stageIntroPrepared,
        job.CharacterReady, Application.isFocused, job.Stage.isPause, elfinBattle.Ready(elfinPending.Count)) == null) return;
    introScope = null;
    RetireTweenHooks(); // Native detours must be gone before the first music/notes frame.
    job.Action.Invoke();
    Trace($"Song callback consumed once; fallback={fallback}, markers={stageIntroPrepared}, character={job.CharacterReady}, focused={Application.isFocused}, paused={job.Stage.isPause}, generation={intro.Generation}.");
  }

  private void RunResume() {
    var job = resume.Take(Time.frameCount);
    if (job == null) return;
    try {
      // Native Pause clears isInGame before setting isPause. Do not require isInGame here.
      if (!job.Panel || !SameBattle(job) || !SkipPolicy.ReadyToResume(job.Stage.isPause, job.Stage.isDead)) return;
      if (!CanResume() || Compatibility.Conflicts(resumeTargets, Warn)) {
        RestorePause(job);
        return;
      }
      // Native Resume closes the countdown, restores input and resumes once.
      // OnEnable was skipped, so no three-second callback can resume it again.
      job.Panel.Resume();
      Trace("Resumed via native Pnl321.Resume (no countdown coroutine created).");
    } catch { RestorePause(job); throw; }
    finally { HideCountdown(job); }
  }

  private void HideCountdown(ResumeJob job) {
    try {
      if (job.Panel && job.Panel.gameObject.activeInHierarchy) job.Panel.gameObject.SetActive(false);
    } catch (Exception ex) { Warn($"Could not close cancelled countdown: {ex.Message}"); }
  }

  private static bool SameBattle(ResumeJob job) => job.Panel && job.Panel.gameObject.scene.name == "GameMain" &&
    job.Stage.Pointer == Stage.Pointer && !job.Stage.isDead;

  private void RestorePause(ResumeJob job) {
    try {
      if (!SameBattle(job) || !job.Stage.isPause) return;
      var panel = PnlBattle.instance?.pnlPause;
      if (panel != null && panel) {
        panel.SetActive(true);
        var controller = panel.GetComponent<GameMainPnlPause>();
        if (controller) controller.Show();
      }
    } catch (Exception ex) { Warn($"Could not restore pause UI: {ex.Message}"); }
  }

  private void CancelResume(bool reopenPause) {
    var job = resume.Pending;
    resume.Invalidate(); // Clear first: SetActive(false) invokes OnDisable synchronously.
    if (job == null) return;
    HideCountdown(job);
    if (reopenPause) RestorePause(job);
  }

  private void Invalidate(bool clearElfin = true) {
    intro.Invalidate();
    BeginIntroScope();
    if (clearElfin) {
      elfinBattle.Invalidate();
      foreach (var pending in elfinPending.Values) pending.Gate.Invalidate();
      elfinPending.Clear();
      elfinProbe.Reset();
      elfinWarningLogged = false;
    }
    CancelResume(false);
  }
  private static void FocusLostPrefix(out ResumeJob? __state) {
    __state = Instance?.resume.Pending;
    Instance?.CancelResume(false);
  }
  private static void FocusLostPostfix(ResumeJob? __state) {
    if (__state != null) Instance?.RestorePause(__state);
  }
  private static void InvalidatePrefix() => Instance?.Invalidate();
  private static void PausePrefix() => Instance?.CancelResume(reopenPause: true);

  private static void IntroPrefix(PnlBattle __instance, out IntroDelayState? __state) {
    __state = null;
    var self = Instance;
    if (self == null) return;
    try {
      // Battle lifecycle hooks own elfin cancellation. Its event subscriber may have
      // already registered a sequence before this UI callback runs.
      self.Invalidate(clearElfin: false);
      var context = self.Context(__instance);
      if (!self.introAvailable || !SkipPolicy.Intro(self.Settings, context)) {
        self.Trace($"Intro gate: owner={__instance.gameObject.scene.name}, active={SceneManager.GetActiveScene().name}, focused={Application.isFocused}, context={context}.");
        return;
      }
      if (Compatibility.Conflicts(self.introTargets, self.Warn)) { self.introAvailable = false; return; }
      var stage = Stage;
      self.BeginIntroScope();
      self.introScope = new(__instance, stage, self.intro.Generation);
      string markerReason = "not probed";
      try { self.stageIntroPrepared = HitPointIntro.TryPrepare(self.Trace, out markerReason); }
      catch (Exception ex) { self.Trace($"Marker readiness probe pending; retrying after capture: {ex.Message}"); }
      self.Trace($"Intro capture: generation={self.intro.Generation}, focused={Application.isFocused}, paused={stage.isPause}, markerReason=[{markerReason}].");
      if (!self.stageIntroPrepared)
        self.Trace("Hit marker readiness pending; retrying within this stage's original start window.");
      __state = new(self.introDelayDepth, self.introDelayCalls, self.introDelayBypass,
        self.introPanel, self.introSongAction, self.introSongDelay);
      if (self.delayHooks?.TryEnter() != true) {
        self.introAvailable = false;
        self.introScope = null;
        __state = null;
        return;
      }
      self.introDelayDepth++;
      self.introDelayCalls = 0;
      self.introDelayBypass = 0;
      self.introPanel = __instance;
      self.introSongAction = null;
      self.introSongDelay = 0f;
    } catch (Exception ex) {
      self.introScope = null;
      self.introAvailable = false;
      self.Warn($"Intro left unchanged: {ex.Message}");
    }
  }

  private static bool IntroDelayPrefix([HarmonyArgument(0)] Il2CppSystem.Action action,
      [HarmonyArgument(1)] float delay, ref Sequence? __result) {
    var self = Instance;
    if (self == null || self.introDelayDepth <= 0 || self.introDelayBypass > 0) return true;
    self.introDelayCalls++;
    if (self.introDelayCalls == 1) {
      // Capture the original song callback; after the role completion callback we will start
      // it without the original multi-second gap, leaving only a short asynchronous window.
      self.introSongAction = action;
      self.introSongDelay = delay;
      var scope = self.introScope;
      if (scope != null && scope.Generation == self.intro.Generation) {
        var originalWindow = float.IsFinite(delay) && delay > 0f ? delay : 5f;
        self.intro.Capture(new(scope.Panel, scope.Stage, action,
          Time.realtimeSinceStartup + originalWindow), Time.realtimeSinceStartup + originalWindow, Time.frameCount);
      }
      __result = null;
      return false;
    }
    if (self.introDelayCalls != 2) return true;

    // Capture BEFORE invoking native callbacks: they may restart or exit the battle.
    var generation = self.introScope?.Generation ?? self.intro.Generation;
    // Nested DOTweenUtils.Delay calls from this callback retain their original timing.
    self.introDelayBypass++;
    try { action.Invoke(); }
    finally { self.introDelayBypass--; }
    var songAction = self.introSongAction;
    if (songAction != null && generation == self.intro.Generation) {
      self.introDelayBypass++;
      try {
        var songDelay = IntroDelayPolicy.SongDelay(self.introSongDelay, delay,
          self.skipEntrance.Value && self.entranceSkipAvailable);
        var job = self.intro.Pending;
        if (job != null && generation == self.intro.Generation) {
          Il2CppSystem.Action start = ValueCallback.Create(self.intro.Ticket, MarkIntroReady);
          var songSequence = DOTweenUtils.Delay(start, songDelay);
          var panel = self.introPanel;
          if (panel != null && panel) panel.m_SeqSongPlay = songSequence;
          self.Trace($"Skipped common intro wait; song delay={songDelay:0.###}s, skip character entrance={self.skipEntrance.Value && self.entranceSkipAvailable}.");
        }
      } finally {
        self.introDelayBypass--;
      }
    }
    self.introSongAction = null;
    self.introSongDelay = 0f;
    __result = null;
    return false;
  }

  private static void MarkIntroReady(IntroStartTicket ticket) => Instance?.intro.MarkFastPathReady(ticket);

  private static void EntranceWaitPostfix(object __instance, bool __result) {
    var self = Instance;
    if (self == null || !__result) return;
    try {
      if (!self.IntroScopeAllowsSkip() || !self.skipEntrance.Value || !self.entranceSkipAvailable) return;
      var type = __instance.GetType();
      var state = type.GetProperty("__1__state", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
      var current = type.GetProperty("__2__current", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
      if (state == null || current == null) throw new MissingMemberException(type.FullName, "iterator state/current");
      if ((int)state.GetValue(__instance)! != 1 || current.GetValue(__instance) == null) return;
      // Yield once, not for 0.1/3 seconds; the native MoveNext still performs activation,
      // control unlock and event dispatch on its next invocation. No global time change.
      current.SetValue(__instance, null);
      self.Trace($"Skipped character entrance wait in {type.Name}.");
    } catch (Exception ex) {
      self.entranceSkipAvailable = false;
      self.Warn($"Character entrance skip unavailable; preserving original role-to-song gap: {ex.Message}");
    }
  }

  private static Exception? IntroFinalizer(Exception? __exception, IntroDelayState? __state) {
    if (__state == null) return __exception;
    var self = Instance;
    if (self == null) return __exception;
    int calls = self.introDelayCalls;
    self.introDelayDepth = __state.Depth;
    self.introDelayCalls = __state.Calls;
    self.introDelayBypass = __state.Bypass;
    self.introPanel = __state.Panel;
    self.introSongAction = __state.SongAction;
    self.introSongDelay = __state.SongDelay;
    self.delayHooks!.Exit(); // Only request retirement; do not unhook from this finalizer.
    if (calls != IntroDelayPolicy.ExpectedCalls) {
      self.Warn($"Intro fast path unavailable: expected {IntroDelayPolicy.ExpectedCalls} UI delays, intercepted {calls}; retaining the original song callback for deadline fallback.");
    } else if (__exception != null && self.intro.HasPending) {
      self.Warn($"Intro startup scheduling failed; retaining the original song callback for deadline fallback: {__exception.Message}");
    } else if (__exception == null) {
      self.Trace("Intro delay interception completed (two native UI delays).");
    }
    return __exception;
  }

  private static void ElfinStartPrefix(ElfinCreate __instance, out ElfinStartState? __state) {
    __state = null;
    var self = Instance;
    if (self == null) return;
    var frame = new ElfinStartFrame(__instance, false, self.elfinGeneration);
    __state = new(frame, self.elfinStartFrames.Count);
    self.elfinStartFrames.Push(frame); // Mask any outer scope before fallible eligibility checks.
    try {
      var eligible = self.CanSkipEntrance();
      self.Trace($"Elfin start scope: owner={__instance.Pointer}, eligible={eligible}, generation={self.elfinGeneration}, context={self.Context()}.");
      if (eligible && Compatibility.Conflicts(self.elfinTargets, self.Warn)) {
        self.elfinSkipAvailable = false;
        eligible = false;
      }
      if (!eligible) return;
      // Native normally unregisters this handler after one invocation. Any repetition
      // is ambiguous: retain native timing and reject older display callbacks.
      if (!self.elfinBattle.RegisterOwner(__instance.Pointer)) {
        if (self.elfinPending.Remove(__instance.Pointer, out var previous)) previous.Gate.Invalidate();
        self.WarnOnceElfin("Repeated elfin owner; native entrance and song deadline fallback retained.");
        return;
      }
      if (self.elfinHooks?.TryEnter() != true) return;
      frame.HooksEntered = true;
      frame.Scope.Enable();
    } catch (Exception ex) { self.WarnOnceElfin($"Elfin scope unavailable; native entrance retained: {ex.Message}"); }
  }

  private static Exception? ElfinStartFinalizer(Exception? __exception, ElfinStartState? __state) {
    var self = Instance;
    if (self == null || __state == null) return __exception;
    while (self.elfinStartFrames.Count > __state.Depth) self.elfinStartFrames.Pop();
    if (__state.Frame.HooksEntered) self.elfinHooks!.Exit();
    if (!__state.Frame.Scope.Shortened || __state.Frame.Generation != self.elfinGeneration) return __exception;
    if (__exception != null || !__state.Frame.DisplayCallbackInstalled) { self.elfinBattle.Fail(); return __exception; }
    if (self.elfinBattle.Failed) return __exception;
    try {
      var owner = __state.Frame.Owner;
      var sequence = __state.Frame.Scope.Sequence;
      if (owner && owner.m_ElfinObject) {
        var ticket = new ElfinIntroGate(self.elfinGeneration, owner.Pointer, owner.m_ElfinObject.Pointer,
          sequence, Time.realtimeSinceStartup + 2.55f);
        self.elfinPending[owner.Pointer] = new(owner, owner.m_ElfinObject.Pointer, sequence, ticket);
        self.Trace($"Elfin entrance captured: owner={owner.Pointer}, object={owner.m_ElfinObject.Pointer}, sequence={sequence}, generation={self.elfinGeneration}.");
      } else self.elfinBattle.Fail();
    } catch (Exception ex) {
      self.elfinBattle.Fail();
      self.WarnOnceElfin($"Elfin entrance tracking unavailable; native display retained: {ex.Message}");
    }
    return __exception;
  }

  private static void ElfinSequencePostfix(Sequence __result) {
    var self = Instance;
    if (self != null && self.elfinStartFrames.Count > 0 && __result != null) {
      self.elfinStartFrames.Peek().Scope.ObserveSequence(__result.Pointer);
      self.Trace($"Elfin sequence observed: {__result.Pointer}.");
    }
  }

  private static void ElfinIntervalPrefix(Sequence __0, ref float __1) {
    var self = Instance;
    if (self == null || __0 == null || self.elfinStartFrames.Count == 0) return;
    try {
      var frame = self.elfinStartFrames.Peek();
      if (frame.Generation != self.elfinGeneration) return;
      if (!ElfinIntro.Supports(frame.Owner, out var reason)) {
        self.Trace($"Elfin interval retained: interval={__1}, reason=[{reason}].");
        return;
      }
      if (!frame.Scope.TryShorten(__0.Pointer, __1)) {
        self.Trace($"Elfin interval retained by scope: interval={__1}, actual={__0.Pointer}, expected={frame.Scope.Sequence}.");
        return;
      }
      __1 = 0f;
      self.Trace($"Elfin entrance wait shortened for owner={frame.Owner.Pointer}, sequence={__0.Pointer}; 0.05s display interval preserved.");
    } catch (Exception ex) { self.WarnOnceElfin($"Elfin interval left unchanged: {ex.Message}"); }
  }

  private static void ElfinAppendCallbackPostfix(Sequence __0) {
    var self = Instance;
    if (self == null || __0 == null || self.elfinStartFrames.Count == 0) return;
    var frame = self.elfinStartFrames.Peek();
    if (frame.CallbackBypass || !frame.Scope.ObserveCallback(__0.Pointer)) return;
    try {
      var ticket = new ElfinCallbackTicket(self.elfinBattle.Identity, frame.Generation,
        frame.Owner.Pointer, frame.Owner.m_ElfinObject.Pointer, frame.Scope.Sequence);
      TweenCallback ready = ValueCallback.Create(ticket, ElfinVisible);
      frame.CallbackBypass = true;
      // Append after (and preserve) the native renderer callback on this exact sequence.
      TweenSettingsExtensions.AppendCallback(__0, ready);
      frame.DisplayCallbackInstalled = true;
    } catch (Exception ex) {
      self.elfinBattle.Fail();
      self.WarnOnceElfin($"Elfin sequence callback unavailable; retaining native animation: {ex.Message}");
    } finally { frame.CallbackBypass = false; }
  }

  private static void ElfinVisible(ElfinCallbackTicket ticket) {
    var self = Instance;
    if (self == null || !self.elfinPending.TryGetValue(ticket.Owner, out var pending) ||
        !ticket.Matches(self.elfinBattle.Identity, self.elfinGeneration, pending.Owner.Pointer,
          pending.ObjectPointer, pending.SequencePointer)) return;
    try {
      if (!pending.Owner || !pending.Owner.m_ElfinObject ||
          !pending.Gate.MarkVisible(self.elfinGeneration, ticket.Owner,
            pending.Owner.m_ElfinObject.Pointer)) return;
      self.elfinProbe.Reset();
      self.Trace($"Elfin native renderer callback completed: owner={ticket.Owner}, sequence={ticket.Sequence}.");
    } catch (Exception ex) {
      self.WarnOnceElfin($"Elfin standby sampling unavailable; native animation continues: {ex.Message}");
    }
  }

  private void WarnOnceElfin(string text) {
    if (elfinWarningLogged) return;
    elfinWarningLogged = true;
    Warn(text);
  }

  private static bool CountdownPrefix(Pnl321 __instance) {
    var self = Instance;
    if (self == null) return true;
    try {
      if (!self.CanResume() || !SkipPolicy.ReadyToResume(Stage.isPause, Stage.isDead)) return true;
      if (Compatibility.Conflicts(self.resumeTargets, self.Warn)) { self.resumeAvailable = false; return true; }
      // A repeated activation must not create an untracked native delayed resume.
      if (self.resume.Pending?.Panel.Pointer != __instance.Pointer) {
        self.CancelResume(reopenPause: false);
        self.resume.Schedule(new(__instance, Stage), Time.frameCount);
      }
      // Do not SetActive(false) while Unity is still dispatching OnEnable.
      // Let native Resume hide it next frame; no audio or timed callback is created.
      return false;
    } catch (Exception ex) {
      self.resume.Invalidate();
      self.resumeAvailable = false;
      self.Warn($"Resume skip unavailable: {ex.Message}");
      return true;
    }
  }

  private static void CountdownDisabled(Pnl321 __instance) {
    var self = Instance;
    if (self != null && self.resume.Pending?.Panel.Pointer == __instance.Pointer)
      self.resume.Invalidate();
  }

  private static void ReadyPrefix(PnlReadyToggle __instance, out ReadyScope? __state) {
    __state = null;
    var self = Instance;
    if (self == null) return;
    try {
      if (!self.IntroScopeAllowsSkip() || self.readyScopes.ContainsKey(__instance.Pointer)) return;
      if (Compatibility.Conflicts(self.introTargets, self.Warn)) { self.introAvailable = false; return; }
      __state = new ReadyScope { Panel = __instance };
      self.readyScopes.Add(__instance.Pointer, __state);
    } catch (Exception ex) { self.introAvailable = false; self.Warn($"Ready UI left unchanged: {ex.Message}"); }
  }

  private static void ReadySelectedPostfix(PnlReadyToggle __instance) {
    var self = Instance;
    if (self == null || !self.readyScopes.TryGetValue(__instance.Pointer, out var scope)) return;
    try {
      var comp = __instance.m_CurReadyComp;
      if (comp == null || scope.Changed) return;
      scope.Comp = comp;
      scope.Name = comp.animName;
      scope.Clip = __instance.m_ReadyClip;
      scope.Changed = true;
      // The native caller INLINES playback: patching PlayReadyCompAnimation alone does not work.
      // Preserve SetCurReadyComp's title/selection logic, suppress only the selected Ready overlay.
      comp.animName = "";
      __instance.m_ReadyClip = null;
      if (comp.ready) comp.ready.SetActive(false);
      self.Trace("Ready overlay and voice suppressed for this stage-start call.");
    } catch (Exception ex) { self.introAvailable = false; self.Warn($"Ready suppression failed: {ex.Message}"); }
  }

  private static Exception? ReadyFinalizer(Exception? __exception, ReadyScope? __state) {
    if (__state == null) return __exception;
    try {
      if (__state.Changed) {
        if (__state.Comp != null) __state.Comp.animName = __state.Name;
        if (__state.Panel) __state.Panel.m_ReadyClip = __state.Clip;
      }
    } catch (Exception ex) { Instance?.Warn($"Ready UI restore failed: {ex.Message}"); }
    finally { Instance?.readyScopes.Remove(__state.Panel.Pointer); }
    return __exception;
  }

  public override void OnSceneWasUnloaded(int buildIndex, string sceneName) { if (sceneName == "GameMain") Invalidate(); }
  // Additive UI/loading scene notifications must not invalidate a live battle startup.
  // InitGame/Exit/Dead/End/GameRestart and GameMain unload own cancellation.
  private void Unpatch() {
    try { patcher?.UnpatchSelf(); }
    catch (Exception ex) { Warn($"Could not remove all own patches; disabled hooks remain inert: {ex.Message}"); }
  }

  public override void OnDeinitializeMelon() {
    compatible = introAvailable = resumeAvailable = false;
    intro.Invalidate();
    stageIntroPrepared = false;
    markerProbe.Reset();
    introScope = null;
    introDelayDepth = introDelayCalls = introDelayBypass = 0;
    introPanel = null;
    introSongAction = null;
    introSongDelay = 0f;
    CancelResume(reopenPause: true);
    foreach (var scope in readyScopes.Values.ToArray()) ReadyFinalizer(null, scope);
    readyScopes.Clear();
    foreach (var pending in elfinPending.Values) pending.Gate.Invalidate();
    elfinPending.Clear();
    elfinStartFrames.Clear();
    elfinBattle.Invalidate();
    elfinSkipAvailable = false;
    bool nativeRemoved = (delayHooks?.Shutdown(nativeTweenDepth == 0) ?? true) &
      (elfinHooks?.Shutdown(nativeTweenDepth == 0) ?? true);
    if (!nativeRemoved) {
      failedCleanupAnchor = this; // A failed native detach must never leave an unrooted function pointer.
      Warn("Native hook cleanup incomplete; inert callbacks remain rooted until process exit.");
    }
    Unpatch();
    transientTargets.Clear();
    introTargets.Clear();
    resumeTargets.Clear();
    elfinTargets.Clear();
    appendIntervalTarget = sequenceTarget = appendCallbackTarget = null;
    patcher = null;
    Instance = null;
  }
}
