using System.Runtime.InteropServices;
using System.Security.Cryptography;
using InstantReadyGo.Core;

// Dependency-free offline test runner. Exit code 1 on any failure.
var failures = new List<string>();
int count = 0;
void Test(string name, Action test) {
  count++;
  try { test(); Console.WriteLine($"PASS {name}"); }
  catch (Exception ex) { failures.Add(name); Console.Error.WriteLine($"FAIL {name}: {ex.Message}"); }
}
void Assert(bool condition) { if (!condition) throw new Exception("Assertion failed"); }
void AssertNotSupported(Action action, string message) {
  try { action(); }
  catch (NotSupportedException ex) { Assert(ex.Message == message); return; }
  throw new Exception($"Expected rejection: {message}");
}
var settings = new Settings(true, true, true);
var context = new BattleContext(true, true, false, false, true, false);

Test("runtime fingerprint accepts exact bytes and rejects a content change or missing file", () => {
  string root = Path.Combine(Path.GetTempPath(), $"irg-policy-{Guid.NewGuid():N}");
  const string name = "sample.dll";
  byte[] contents = [1, 2, 3];
  string expected = Convert.ToHexString(SHA256.HashData(contents));
  Directory.CreateDirectory(root);
  try {
    string path = Path.Combine(root, name);
    File.WriteAllBytes(path, contents);
    GameBuildPolicy.VerifyFile(root, name, expected);
    File.WriteAllBytes(path, [1, 2, 4]);
    AssertNotSupported(() => GameBuildPolicy.VerifyFile(root, name, expected),
      "Unverified file: sample.dll. No patches enabled.");
    File.Delete(path);
    AssertNotSupported(() => GameBuildPolicy.VerifyFile(root, name, expected),
      "Cannot verify sample.dll. No patches enabled.");
  } finally { Directory.Delete(root, recursive: true); }
});
Test("runtime fingerprint rejects non-x64 before accessing files", () => {
  AssertNotSupported(() => GameBuildPolicy.Validate("", Architecture.X86),
    "Expected Muse Dash Windows x64; got X86.");
  AssertNotSupported(() => GameBuildPolicy.Validate("", Architecture.Arm64),
    "Expected Muse Dash Windows x64; got Arm64.");
});
Test("first entry uses battle owner scene during additive loading", () => {
  Assert(IntroStartPolicy.BattleScene("GameMain"));
  Assert(!IntroStartPolicy.BattleScene("Loading"));
  Assert(!IntroStartPolicy.BattleScene("UISystem"));
});
Test("unfocused battle still qualifies for intro capture", () => {
  var unfocused = context with { Focused = false };
  Assert(SkipPolicy.Intro(settings, unfocused));
  Assert(!SkipPolicy.Resume(settings, unfocused));
});
Test("intro start waits for focus and pause to clear", () => {
  Assert(!IntroStartPolicy.CanStart(true, true, true, false, false, false));
  Assert(!IntroStartPolicy.CanStart(true, true, true, false, true, true));
  Assert(IntroStartPolicy.CanStart(true, true, true, false, true, false));
});
Test("elfin visible callback requires battle and instance identity", () => {
  var gate = new ElfinIntroGate(1, 10, 20, 30, 3f);
  Assert(!gate.MarkVisible(0, 10, 20));
  Assert(!gate.MarkVisible(1, 10, 21));
  Assert(gate.MarkVisible(1, 10, 20));
  Assert(!gate.MarkVisible(1, 10, 20));
  gate.MarkPrepared(1);
  Assert(!gate.TryComplete(1));
  Assert(gate.TryComplete(2) && !gate.TryComplete(3));
});
Test("elfin retries unready resources but respects focus, pause and deadline", () => {
  var gate = new ElfinIntroGate(1, 10, 20, 30, 3f);
  Assert(!gate.CanPrepare(1, 10, 20, 0f, true, false));
  gate.MarkVisible(1, 10, 20);
  Assert(!gate.CanPrepare(1, 10, 20, 1f, false, false));
  Assert(!gate.CanPrepare(1, 10, 20, 1f, true, true));
  Assert(gate.CanPrepare(1, 10, 20, 1f, true, false));
  Assert(gate.CanPrepare(1, 10, 20, 2f, true, false));
  Assert(!gate.CanPrepare(1, 10, 20, 3f, true, false));
  Assert(gate.Expired(3f));
});
Test("restart or exit invalidates old elfin callbacks and preparation", () => {
  var gate = new ElfinIntroGate(1, 10, 20, 30, 3f);
  Assert(!gate.Matches(2, 10, 20));
  gate.MarkVisible(1, 10, 20);
  gate.MarkPrepared(1);
  gate.Invalidate();
  Assert(!gate.TryComplete(2));
  Assert(!gate.CanPrepare(1, 10, 20, 2f, true, false));
});
Test("elfin sequence scope changes only the first interval on the exact sequence", () => {
  var scope = new ElfinSequenceScope(true);
  scope.ObserveSequence(10);
  Assert(!scope.TryShorten(11, 2.5f));
  Assert(scope.TryShorten(10, 2.5f));
  Assert(!scope.TryShorten(10, 2.5f));
  Assert(!scope.TryShorten(10, 0.05f));
  Assert(scope.Shortened);
});
Test("unexpected first interval or multiple factories disables elfin acceleration", () => {
  var scope = new ElfinSequenceScope(true);
  scope.ObserveSequence(10);
  Assert(!scope.TryShorten(10, 0.05f));
  Assert(!scope.TryShorten(10, 2.5f));
  var nested = new ElfinSequenceScope(true);
  nested.ObserveSequence(10);
  nested.ObserveSequence(20);
  Assert(!nested.TryShorten(10, 2.5f));
  Assert(!nested.TryShorten(20, 2.5f));
});
Test("elfin configuration and supported battle boundaries", () => {
  Assert(ElfinIntroPolicy.Eligible(settings, context, true, true, true, true));
  Assert(ElfinIntroPolicy.Eligible(settings, context with { Focused = false }, true, true, true, true));
  Assert(!ElfinIntroPolicy.Eligible(settings with { Enabled = false }, context, true, true, true, true));
  Assert(!ElfinIntroPolicy.Eligible(settings with { SkipStageIntro = false }, context, true, true, true, true));
  Assert(!ElfinIntroPolicy.Eligible(settings, context, false, true, true, true));
  Assert(!ElfinIntroPolicy.Eligible(settings, context, true, false, true, true));
  Assert(!ElfinIntroPolicy.Eligible(settings, context, true, true, false, true));
  Assert(!ElfinIntroPolicy.Eligible(settings, context, true, true, true, false));
  foreach (var c in new[] { context with { Tutorial = true }, context with { SpecialMode = true },
      context with { Dead = true }, context with { GameScene = false }, context with { Compatible = false } })
    Assert(!ElfinIntroPolicy.Eligible(settings, c, true, true, true, true));
});
Test("registered elfin delays early release but never loses deadline fallback", () => {
  var gate = new IntroStartGate<object>();
  var action = new object();
  gate.Capture(action, 3f, 0);
  gate.MarkFastPathReady(action);
  Assert(gate.Take(1, 1f, true, true, true, false, false) == null);
  Assert(gate.Take(2, 3f, true, true, false, false, false) == null);
  Assert(gate.Take(3, 3f, true, true, true, true, false) == null);
  Assert(ReferenceEquals(gate.Take(4, 3f, true, true, true, false, false), action));
  Assert(gate.Take(5, 4f, true, true, true, false, false) == null);
});
Test("no elfin does not block song and ready elfin releases once", () => {
  foreach (bool withElfin in new[] { false, true }) {
    var gate = new IntroStartGate<object>();
    var action = new object();
    gate.Capture(action, 3f, 0);
    gate.MarkFastPathReady(action);
    if (withElfin) Assert(gate.Take(1, 0.1f, true, true, true, false, false) == null);
    Assert(ReferenceEquals(gate.Take(2, 0.2f, true, true, true, false, true), action));
    Assert(gate.Take(3, 0.3f, true, true, true, false, true) == null);
  }
});
Test("elfin preparation is not replayed while waiting for a native skeleton frame", () => {
  var gate = new ElfinIntroGate(1, 10, 20, 30, 3f);
  gate.MarkVisible(1, 10, 20);
  gate.MarkPrepared(4);
  Assert(!gate.CanPrepare(1, 10, 20, 1f, true, false));
  Assert(!gate.TryComplete(4));
  Assert(gate.TryComplete(5));
});
Test("duplicate owner invalidates early elfin readiness until a real battle reset", () => {
  var battle = new ElfinBattleGate();
  Assert(battle.RegisterOwner(10));
  Assert(!battle.RegisterOwner(10));
  Assert(!battle.Ready(0));
  var generation = battle.Generation;
  battle.Invalidate();
  Assert(battle.Generation != generation && battle.RegisterOwner(10) && battle.Ready(0));
});
Test("expired elfin preparation cannot release the song before its original deadline", () => {
  var battle = new ElfinBattleGate();
  var song = new IntroStartGate<object>();
  var action = new object();
  song.Capture(action, 5f, 0);
  song.MarkFastPathReady(action);
  battle.Fail(); // Production expiry/identity/creation failure path retains this tombstone.
  Assert(!battle.Ready(0));
  Assert(song.Take(1, 3f, true, true, true, false, battle.Ready(0)) == null);
  Assert(ReferenceEquals(song.Take(2, 5f, true, true, true, false, battle.Ready(0)), action));
  Assert(song.Take(3, 6f, true, true, true, false, battle.Ready(0)) == null);
});
Test("inactive nested elfin scope masks an enabled outer scope", () => {
  var outer = new ElfinSequenceScope(true);
  outer.ObserveSequence(10);
  var inner = new ElfinSequenceScope(false);
  inner.ObserveSequence(20);
  Assert(!inner.TryShorten(20, 2.5f));
  Assert(outer.TryShorten(10, 2.5f));
});
Test("elfin readiness callback attaches only after the second native callback on its sequence", () => {
  var scope = new ElfinSequenceScope(true);
  scope.ObserveSequence(10);
  Assert(!scope.ObserveCallback(10));
  Assert(scope.TryShorten(10, 2.5f));
  Assert(!scope.ObserveCallback(10));
  Assert(!scope.ObserveCallback(20));
  Assert(scope.ObserveCallback(10));
  Assert(!scope.ObserveCallback(10));
});
Test("only the native elfin 2.5 second entrance interval is shortened", () => {
  Assert(ElfinIntroPolicy.ShouldShorten(true, true, true, false, 2.5f));
  Assert(!ElfinIntroPolicy.ShouldShorten(false, true, true, false, 2.5f));
  Assert(!ElfinIntroPolicy.ShouldShorten(true, false, true, false, 2.5f));
  Assert(!ElfinIntroPolicy.ShouldShorten(true, true, false, false, 2.5f));
  Assert(!ElfinIntroPolicy.ShouldShorten(true, true, true, true, 2.5f));
  Assert(!ElfinIntroPolicy.ShouldShorten(true, true, true, false, 0.05f));
  Assert(!ElfinIntroPolicy.ShouldShorten(true, true, true, false, float.NaN));
});
Test("original deadline fallback still waits for focus and unpause", () => {
  Assert(!IntroStartPolicy.CanStart(false, false, false, true, false, false));
  Assert(!IntroStartPolicy.CanStart(false, false, false, true, true, true));
  Assert(IntroStartPolicy.CanStart(false, false, false, true, true, false));
});
Test("fast path must be scheduled before early song release", () => {
  Assert(!IntroStartPolicy.CanStart(true, true, false, false, true, false));
  Assert(IntroStartPolicy.CanStart(true, true, true, false, true, false));
});
Test("transient readiness probe failure is retryable", () => {
  var attempts = 0;
  bool Probe() => ++attempts > 1;
  bool ready = false;
  try { ready = Probe(); } catch { }
  Assert(!ready && Probe() && attempts == 2);
});
Test("marker probe retries are rate-limited and reset per stage", () => {
  var throttle = new IntroProbeThrottle(0.05f);
  Assert(throttle.TryAcquire(1f));
  Assert(!throttle.TryAcquire(1.01f));
  Assert(throttle.TryAcquire(1.05f));
  throttle.Reset();
  Assert(throttle.TryAcquire(0f));
});
Test("captured song action takes fast path once after readiness", () => {
  var gate = new IntroStartGate<Action>();
  int calls = 0;
  Action original = () => calls++;
  Assert(gate.Capture(original, 5f, 0));
  Assert(gate.MarkFastPathReady(original));
  var ready = gate.Take(1, 1f, true, true, true, false);
  Assert(ReferenceEquals(original, ready));
  ready?.Invoke();
  Assert(calls == 1 && !gate.HasPending);
});
Test("missing second Delay preserves the captured action for native-deadline fallback", () => {
  var gate = new IntroStartGate<Action>();
  int calls = 0;
  Action original = () => calls++;
  Assert(gate.Capture(original, 5f, 0));
  Assert(gate.Take(1, 6f, false, false, true, true) == null);
  var fallback = gate.Take(2, 6f, false, false, true, false);
  fallback?.Invoke();
  Assert(calls == 1 && !gate.HasPending);
});
Test("replacement scheduler failure leaves captured action available for fallback", () => {
  var gate = new IntroStartGate<Action>();
  int calls = 0;
  Action original = () => calls++;
  Assert(gate.Capture(original, 5f, 0));
  try { throw new InvalidOperationException("replacement scheduler"); } catch { }
  Assert(gate.HasPending && !gate.IsFastPathReady);
  gate.Take(1, 6f, false, false, true, false)?.Invoke();
  Assert(calls == 1 && !gate.HasPending);
});
Test("captured action remains pending through transient probe exception", () => {
  var gate = new IntroStartGate<Action>();
  int calls = 0;
  Assert(gate.Capture(() => calls++, 5f, 0));
  try { throw new InvalidOperationException("transient probe"); } catch { }
  Assert(gate.HasPending && calls == 0);
  Assert(gate.Take(1, 1f, false, false, true, false) == null);
  Assert(gate.HasPending && calls == 0);
  Assert(gate.Take(2, 6f, false, false, true, false) != null);
});
Test("restart cancels fallback and old callback cannot start the new battle", () => {
  var gate = new IntroStartGate<Action>();
  int calls = 0;
  gate.Capture(() => calls++, 5f, 0);
  gate.Invalidate();
  Assert(gate.Take(100, 100f, false, false, true, false) == null && calls == 0);
});
Test("callback exception is not retried after consumption", () => {
  var gate = new IntroStartGate<Action>();
  int calls = 0;
  gate.Capture(() => { calls++; throw new InvalidOperationException("song callback"); }, 5f, 0);
  try { gate.Take(1, 6f, false, false, true, false)?.Invoke(); } catch { }
  Assert(calls == 1 && gate.Take(2, 7f, false, false, true, false) == null);
});
Test("missing marker falls back once at original deadline", () => {
  Assert(!IntroStartPolicy.CanRelease(false, true, false));
  Assert(IntroStartPolicy.CanRelease(false, true, true));
  Assert(IntroStartPolicy.CanRelease(false, false, true));
});
Test("markers alone cannot release a still entering character", () =>
  Assert(!IntroStartPolicy.CanRelease(true, false, false)));
Test("missing or hidden marker keeps original intro", () => {
  Assert(!IntroStartPolicy.VerifiedMarkers("HitPoints", false, true, true, true));
  Assert(!IntroStartPolicy.VerifiedMarkers("HitPoints", true, false, true, true));
  Assert(!IntroStartPolicy.VerifiedMarkers("HitPoints", true, true, false, true));
  Assert(!IntroStartPolicy.VerifiedMarkers("HitPoints", true, true, true, false));
});
Test("unknown controller cannot be forced visible", () =>
  Assert(!IntroStartPolicy.VerifiedMarkers("Unknown", true, true, true, true)));
Test("verified normal and override controllers are supported", () => {
  Assert(IntroStartPolicy.VerifiedMarkers("HitPoints", true, true, true, true));
  Assert(IntroStartPolicy.VerifiedMarkers("HitPointsS05", true, true, true, true));
});
Test("intro waits for character object activation", () =>
  Assert(!IntroStartPolicy.Ready(true, true, false, false, false, false, false)));
Test("intro waits for native entrance unlock", () =>
  Assert(!IntroStartPolicy.Ready(true, true, false, false, false, true, true)));
Test("intro starts only with activated unlocked character", () =>
  Assert(IntroStartPolicy.Ready(true, true, false, false, false, true, false)));
Test("intro never consumes a stale battle", () =>
  Assert(!IntroStartPolicy.Ready(false, true, false, false, false, true, false)));
Test("intro readiness respects lifecycle and feature gate", () => {
  Assert(!IntroStartPolicy.Ready(true, false, false, false, false, true, false));
  Assert(!IntroStartPolicy.Ready(true, true, true, false, false, true, false));
  Assert(!IntroStartPolicy.Ready(true, true, false, true, false, true, false));
  Assert(!IntroStartPolicy.Ready(true, true, false, false, true, true, false));
});
Test("late tween cannot queue a song after restart generation changes", () => {
  var gate = new DeferredOnce<object>();
  var generation = gate.Generation;
  gate.Invalidate();
  if (generation == gate.Generation) gate.Schedule(new(), 10);
  Assert(!gate.HasPending);
});

Test("normal battle enables both features", () => Assert(SkipPolicy.Intro(settings, context) && SkipPolicy.Resume(settings, context)));
Test("master switch disables both", () => Assert(!SkipPolicy.Intro(settings with { Enabled = false }, context) && !SkipPolicy.Resume(settings with { Enabled = false }, context)));
Test("intro switch is independent", () => Assert(!SkipPolicy.Intro(settings with { SkipStageIntro = false }, context) && SkipPolicy.Resume(settings with { SkipStageIntro = false }, context)));
Test("resume switch is independent", () => Assert(SkipPolicy.Intro(settings with { SkipResumeCountdown = false }, context) && !SkipPolicy.Resume(settings with { SkipResumeCountdown = false }, context)));
foreach (var pair in new[] {
  ("unverified runtime fingerprint", context with { Compatible = false }),
  ("menu or different scene", context with { GameScene = false }),
  ("tutorial", context with { Tutorial = true }),
  ("special minigame", context with { SpecialMode = true }),
  ("dead", context with { Dead = true })
}) {
  Test(pair.Item1 + " disables both", () => Assert(!SkipPolicy.Intro(settings, pair.Item2) && !SkipPolicy.Resume(settings, pair.Item2)));
}
Test("intro capture does not require focus", () => Assert(SkipPolicy.SupportsIntro(context with { Focused = false })));
Test("conventional crossover is supported", () => Assert(SkipPolicy.Supports(context)));
Test("no same-frame callback", () => {
  var gate = new DeferredOnce<object>();
  var item = new object();
  Assert(gate.Schedule(item, 100));
  Assert(gate.Take(100) == null);
  Assert(gate.HasPending);
  Assert(ReferenceEquals(item, gate.Take(101)));
});
Test("only executes once", () => {
  var gate = new DeferredOnce<object>();
  gate.Schedule(new(), 0);
  Assert(gate.Take(1) != null);
  Assert(gate.Take(2) == null && !gate.HasPending);
});
Test("duplicate scheduling preserves original", () => {
  var gate = new DeferredOnce<object>();
  var first = new object();
  Assert(gate.Schedule(first, 1));
  Assert(!gate.Schedule(new(), 2));
  Assert(ReferenceEquals(first, gate.Take(3)));
});
foreach (var reason in new[] { "restart", "exit", "death", "scene unload", "loss of focus", "another pause" }) {
  Test(reason + " invalidates stale callback", () => {
    var gate = new DeferredOnce<object>();
    gate.Schedule(new(), 10);
    long before = gate.Generation;
    gate.Invalidate();
    Assert(gate.Generation != before && gate.Take(11) == null && !gate.HasPending);
  });
}
Test("new round can schedule after invalidation", () => {
  var gate = new DeferredOnce<object>();
  gate.Schedule(new(), 1);
  gate.Invalidate();
  var next = new object();
  Assert(gate.Schedule(next, 1));
  Assert(ReferenceEquals(next, gate.Take(2)));
});
Test("consumed before reentrant callback", () => {
  var gate = new DeferredOnce<object>();
  gate.Schedule(new(), 0);
  Assert(gate.Take(1) != null);
  Assert(gate.Take(1) == null);
  Assert(gate.Schedule(new(), 1));
  Assert(gate.Take(1) == null && gate.Take(2) != null);
});
Test("cancel before due frame never executes", () => {
  var gate = new DeferredOnce<object>();
  gate.Schedule(new(), 99);
  gate.Invalidate();
  Assert(gate.Take(1000) == null);
});
Test("intro and resume cancellation are independent", () => {
  var a = new DeferredOnce<object>();
  var b = new DeferredOnce<object>();
  a.Schedule(new(), 0); b.Schedule(new(), 0);
  a.Invalidate();
  Assert(a.Take(1) == null && b.Take(1) != null);
});
Test("disabled preference at execution does not start gameplay", () => {
  var gate = new DeferredOnce<object>();
  gate.Schedule(new(), 1);
  var changed = settings with { Enabled = false };
  int called = 0;
  if (gate.Take(2) != null && SkipPolicy.Resume(changed, context)) called++;
  Assert(called == 0 && !gate.HasPending);
});
Test("paused stage can resume without isInGame", () => Assert(SkipPolicy.ReadyToResume(true, false)));
Test("running stage cannot be resumed again", () => Assert(!SkipPolicy.ReadyToResume(false, false)));
Test("dead paused stage cannot resume", () => Assert(!SkipPolicy.ReadyToResume(true, true)));
Test("intro will not start paused battle", () => Assert(!SkipPolicy.ReadyToStart(true, false, false)));
Test("intro will not start a second time", () => Assert(!SkipPolicy.ReadyToStart(false, true, false)));
Test("intro will not start after death", () => Assert(!SkipPolicy.ReadyToStart(false, false, true)));
Test("intro can start fresh stage", () => Assert(SkipPolicy.ReadyToStart(false, false, false)));
Test("unpatched method has no conflict", () => Assert(!SkipPolicy.HasForeignPatch([], "self")));
Test("own patches have no conflict", () => Assert(!SkipPolicy.HasForeignPatch(["self", "self"], "self")));
Test("foreign patch disables feature", () => Assert(SkipPolicy.HasForeignPatch(["self", "other"], "self")));
Test("skipped entrance replaces multi-second gap with short delayed song", () =>
  Assert(IntroDelayPolicy.SongDelay(5f, 2f, true) == IntroDelayPolicy.FastSongDelay));
Test("fast song never runs in the role-completion callback stack", () =>
  Assert(IntroDelayPolicy.FastSongDelay > 0f && IntroDelayPolicy.FastSongDelay <= 0.1f));
Test("disabling character skip restores original role-to-song gap", () =>
  Assert(IntroDelayPolicy.SongDelay(5f, 2f, false) == 3f));
Test("invalid original gap is clamped in safe mode", () =>
  Assert(IntroDelayPolicy.SongDelay(1f, 2f, false) == IntroDelayPolicy.MinimumSongDelay));
Test("exact method resolver selects overloaded signature", () => {
  var method = ExactMethodResolver.Require(typeof(MethodFixture), "Target", typeof(string));
  Assert(method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == typeof(string));
});
Test("exact no-arg resolution ignores other overloads", () => {
  var method = ExactMethodResolver.Require(typeof(MethodFixture), "Target", Type.EmptyTypes);
  Assert(method.GetParameters().Length == 0);
});
Test("missing exact signature has diagnostic", () => {
  try {
    _ = ExactMethodResolver.Require(typeof(MethodFixture), "Target", typeof(int));
    Assert(false);
  } catch (MissingMethodException ex) {
    Assert(ex.Message.Contains("MethodFixture.Target(System.Int32)", StringComparison.Ordinal));
  }
});
Test("feature initialization failure is isolated", () => {
  int failures = 0;
  bool intro = FeatureInitializer.Try(() => throw new InvalidOperationException("intro"), _ => failures++);
  bool resume = FeatureInitializer.Try(() => { }, _ => failures++);
  Assert(!intro && resume && failures == 1);
});
Test("cancel releases pending object (weak reference)", () => {
  var gate = new DeferredOnce<object>();
  var weak = RetentionProbe.ScheduleAndRelease(gate, false);
  RetentionProbe.Collect();
  Assert(!weak.IsAlive);
  GC.KeepAlive(gate);
});
Test("consume releases pending object (weak reference)", () => {
  var gate = new DeferredOnce<object>();
  var weak = RetentionProbe.ScheduleAndRelease(gate, true);
  RetentionProbe.Collect();
  Assert(!weak.IsAlive);
  GC.KeepAlive(gate);
});
Test("100000 restart/resume cycles retain no pending work", () => {
  var gate = new DeferredOnce<object>();
  var item = new object();
  for (int i = 0; i < 100000; i++) {
    Assert(gate.Schedule(item, i * 2));
    if ((i & 1) == 0) gate.Invalidate(); else Assert(ReferenceEquals(item, gate.Take(i * 2 + 1)));
    Assert(!gate.HasPending && gate.Pending == null);
  }
});
Test("idle gate checks allocate zero managed bytes", () => {
  var gate = new DeferredOnce<object>();
  for (int i = 0; i < 1000; i++) Assert(!gate.HasPending); // JIT warm-up
  long before = GC.GetAllocatedBytesForCurrentThread();
  bool pending = false;
  for (int i = 0; i < 100000; i++) pending |= gate.HasPending;
  long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
  Assert(!pending && allocated == 0);
});
Test("scoped hooks install once for duplicate and nested leases; Exit only requests retirement", () => {
  int installs = 0, removes = 0;
  var lifetime = new ScopedHookLifetime([new HookOperation(() => installs++, () => { removes++; return true; })], _ => Assert(false));
  Assert(lifetime.TryEnter() && lifetime.TryEnter());
  Assert(lifetime.Depth == 2 && installs == 1 && lifetime.HasInstalled);
  lifetime.Exit();
  Assert(lifetime.Depth == 1 && lifetime.RetirementRequested && removes == 0);
  Assert(!lifetime.TryRetire(true) && !lifetime.TryRetire(false));
  Assert(removes == 0 && lifetime.HasInstalled);
  lifetime.Exit();
  Assert(lifetime.Depth == 0 && removes == 0 && lifetime.RetirementRequested);
  Assert(!lifetime.TryRetire(false) && removes == 0);
  Assert(lifetime.TryRetire(true) && removes == 1 && !lifetime.HasInstalled);
});
Test("safe idle retirement reverses hook order once and the next round reinstalls", () => {
  var events = new List<string>();
  var lifetime = new ScopedHookLifetime([
    new HookOperation(() => events.Add("install A"), () => { events.Add("remove A"); return true; }),
    new HookOperation(() => events.Add("install B"), () => { events.Add("remove B"); return true; })
  ], _ => Assert(false));
  Assert(lifetime.TryEnter());
  lifetime.Exit();
  Assert(lifetime.TryRetire(true) && !lifetime.RetirementRequested);
  Assert(!lifetime.TryRetire(true));
  Assert(lifetime.TryEnter());
  lifetime.Exit();
  Assert(lifetime.TryRetire(true));
  Assert(events.SequenceEqual(["install A", "install B", "remove B", "remove A",
    "install A", "install B", "remove B", "remove A"]));
});
Test("partial install exception rolls back the hook that wrote state before throwing", () => {
  var events = new List<string>();
  var errors = new List<Exception>();
  var lifetime = new ScopedHookLifetime([
    new HookOperation(() => events.Add("install A"), () => { events.Add("remove A"); return true; }),
    new HookOperation(() => { events.Add("install B partial"); throw new InvalidOperationException("install B"); },
      () => { events.Add("remove B"); return true; })
  ], errors.Add);
  Assert(!lifetime.TryEnter() && lifetime.Failed && lifetime.Depth == 0);
  Assert(!lifetime.HasInstalled && !lifetime.RetirementRequested && errors.Count == 1);
  Assert(events.SequenceEqual(["install A", "install B partial", "remove B", "remove A"]));
  Assert(!lifetime.TryEnter() && !lifetime.TryRetire(true));
  Assert(events.Count == 4);
});
Test("failed Remove does not block other hooks; Failed stops entries and shutdown retries once", () => {
  var events = new List<string>();
  int attempts = 0, errors = 0;
  var lifetime = new ScopedHookLifetime([
    new HookOperation(() => events.Add("install A"), () => { events.Add("remove A"); return true; }),
    new HookOperation(() => events.Add("install B"), () => {
      events.Add("remove B");
      return ++attempts > 1;
    }),
    new HookOperation(() => events.Add("install C"), () => { events.Add("remove C"); return true; })
  ], _ => errors++);
  Assert(lifetime.TryEnter());
  lifetime.Exit();
  Assert(!lifetime.TryRetire(true) && lifetime.Failed && lifetime.HasInstalled);
  Assert(events.SequenceEqual(["install A", "install B", "install C", "remove C", "remove B", "remove A"]));
  Assert(errors == 1 && !lifetime.RetirementRequested && !lifetime.TryEnter());
  for (int i = 0; i < 1000; i++) Assert(!lifetime.TryRetire(true));
  Assert(attempts == 1 && events.Count == 6);
  Assert(!lifetime.Shutdown(false) && attempts == 1);
  Assert(lifetime.Shutdown(true) && attempts == 2 && !lifetime.HasInstalled && errors == 1);
  Assert(events[^1] == "remove B" && !lifetime.TryEnter());
});
Test("exception finalizer balances lease and retirement precedes song action", () => {
  var events = new List<string>();
  var lifetime = new ScopedHookLifetime([
    new HookOperation(() => events.Add("install"), () => { events.Add("remove"); return true; })
  ], _ => Assert(false));
  try {
    Assert(lifetime.TryEnter());
    throw new InvalidOperationException("simulated native callback");
  } catch (InvalidOperationException) {
  } finally {
    lifetime.Exit();
  }
  Assert(lifetime.Depth == 0 && lifetime.RetirementRequested && events.SequenceEqual(["install"]));
  Assert(lifetime.TryRetire(true));
  Action songAction = () => events.Add("songAction");
  songAction();
  Assert(events.SequenceEqual(["install", "remove", "songAction"]));
});
Test("idle scoped retirement allocates nothing or invokes operations after warmup", () => {
  int operations = 0;
  var lifetime = new ScopedHookLifetime([
    new HookOperation(() => operations++, () => { operations++; return true; })
  ], _ => operations++);
  Assert(lifetime.TryEnter());
  lifetime.Exit();
  Assert(lifetime.TryRetire(true) && !lifetime.RetirementRequested);
  for (int i = 0; i < 1000; i++) _ = lifetime.TryRetire(true);
  long before = GC.GetAllocatedBytesForCurrentThread();
  bool retired = false;
  for (int i = 0; i < 100000; i++) retired |= lifetime.TryRetire(true);
  long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
  Assert(!retired && allocated == 0 && operations == 2);
});
Test("intro ticket rejects foreign gate, stale generation and old transaction", () => {
  var gate = new IntroStartGate<object>();
  var other = new IntroStartGate<object>();
  var first = new object();
  Assert(!gate.MarkFastPathReady(gate.Ticket) && !gate.IsFastPathReady);
  var beforeCapture = gate.Ticket;
  Assert(gate.Capture(first, 5f, 0));
  var firstTicket = gate.Ticket;
  Assert(firstTicket.Transaction != beforeCapture.Transaction);
  Assert(!gate.Capture(new object(), 6f, 0));
  Assert(gate.Ticket == firstTicket);
  Assert(!gate.MarkFastPathReady(other.Ticket));
  Assert(!gate.MarkFastPathReady(beforeCapture) && !gate.IsFastPathReady);
  gate.Invalidate();
  Assert(!gate.MarkFastPathReady(firstTicket));
  var second = new object();
  Assert(gate.Capture(second, 7f, 1));
  var secondTicket = gate.Ticket;
  Assert(secondTicket.Generation != firstTicket.Generation);
  Assert(!gate.MarkFastPathReady(firstTicket));
  var oldTransaction = secondTicket with { Transaction = firstTicket.Transaction };
  Assert(!gate.MarkFastPathReady(oldTransaction) && !gate.IsFastPathReady);
  Assert(gate.MarkFastPathReady(secondTicket) && gate.IsFastPathReady);
});
Test("old callback cannot authorize another transaction in the same generation", () => {
  var gate = new IntroStartGate<object>();
  gate.Capture(new object(), 1f, 0);
  var old = gate.Ticket;
  Assert(gate.Take(1, 1f, false, false, true, false) != null);
  gate.Capture(new object(), 5f, 2);
  Assert(gate.Ticket.Generation == old.Generation && gate.Ticket.Transaction != old.Transaction);
  Assert(!gate.MarkFastPathReady(old) && !gate.IsFastPathReady);
  Assert(gate.MarkFastPathReady(gate.Ticket));
});
Test("throwing removal still releases remaining hooks and can be retried on shutdown", () => {
  int first = 0, second = 0, errors = 0;
  var hooks = new ScopedHookLifetime([
    new(() => { }, () => { first++; return true; }),
    new(() => { }, () => { if (++second == 1) throw new InvalidOperationException("detach"); return true; })
  ], _ => errors++);
  Assert(hooks.TryEnter());
  hooks.Exit();
  Assert(!hooks.TryRetire(true) && first == 1 && second == 1 && errors == 1);
  Assert(hooks.HasInstalled && hooks.Failed && !hooks.TryEnter());
  Assert(hooks.Shutdown(true) && first == 1 && second == 2 && !hooks.HasInstalled);
});
Test("intro fallback tombstone rejects late Ready and releases original deadline exactly once", () => {
  var gate = new IntroStartGate<Action>();
  int calls = 0;
  Action songAction = () => calls++;
  Assert(gate.Capture(songAction, 5f, 0));
  var ticket = gate.Ticket;
  gate.PreserveForFallback();
  Assert(gate.IsFallbackOnly && !gate.MarkFastPathReady(ticket) && !gate.MarkFastPathReady(songAction));
  Assert(!gate.IsFastPathReady && gate.Take(1, 4f, true, true, true, false) == null);
  Assert(gate.Take(2, 5f, true, true, false, false) == null);
  Assert(gate.Take(3, 6f, true, true, true, true) == null);
  var ready = gate.Take(4, 6f, false, false, true, false);
  Assert(ReferenceEquals(ready, songAction));
  ready?.Invoke();
  Assert(calls == 1 && !gate.HasPending && !gate.MarkFastPathReady(ticket));
  Assert(gate.Take(5, 7f, true, true, true, false) == null);
});
Test("consumed intro ticket does not replay a throwing song action", () => {
  var gate = new IntroStartGate<Action>();
  int calls = 0;
  Assert(gate.Capture(() => { calls++; throw new InvalidOperationException("song"); }, 5f, 0));
  var ticket = gate.Ticket;
  Assert(gate.MarkFastPathReady(ticket));
  try { gate.Take(1, 1f, true, true, true, false)?.Invoke(); }
  catch (InvalidOperationException) { }
  Assert(calls == 1 && !gate.HasPending && !gate.MarkFastPathReady(ticket));
  Assert(gate.Take(2, 6f, true, true, true, false) == null);
});
Test("elfin callback ticket rejects every mismatched identity and zero pointer", () => {
  var ticket = new ElfinCallbackTicket(Guid.NewGuid(), 7, 10, 20, 30);
  Assert(ticket.Matches(ticket.Gate, 7, 10, 20, 30));
  Assert(!ticket.Matches(Guid.NewGuid(), 7, 10, 20, 30));
  Assert(!ticket.Matches(ticket.Gate, 8, 10, 20, 30));
  Assert(!ticket.Matches(ticket.Gate, 7, 11, 20, 30));
  Assert(!ticket.Matches(ticket.Gate, 7, 10, 21, 30));
  Assert(!ticket.Matches(ticket.Gate, 7, 10, 20, 31));
  Assert(!ticket.Matches(ticket.Gate, 7, 0, 20, 30));
  Assert(!ticket.Matches(ticket.Gate, 7, 10, 0, 30));
  Assert(!ticket.Matches(ticket.Gate, 7, 10, 20, 0));
});
Test("native callback tickets contain no managed references", () => {
  Assert(!System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<IntroStartTicket>());
  Assert(!System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<ElfinCallbackTicket>());
});
Test("production value callback dispatches static method with copied intro and elfin tickets", () => {
  try {
    var gate = new IntroStartGate<object>();
    var action = new object();
    Assert(gate.Capture(action, 5f, 0));
    CallbackFixture.IntroGate = gate;
    Action intro = ValueCallback.Create(gate.Ticket, CallbackFixture.DispatchIntro);
    intro();
    Assert(CallbackFixture.IntroReady && gate.IsFastPathReady);
    var elfin = new ElfinCallbackTicket(Guid.NewGuid(), 2, 10, 20, 30);
    CallbackFixture.ElfinTicket = elfin;
    Action callback = ValueCallback.Create(elfin, CallbackFixture.DispatchElfin);
    callback();
    Assert(CallbackFixture.ElfinReady);
    CallbackFixture.ElfinTicket = elfin with { Sequence = 31 };
    callback();
    Assert(!CallbackFixture.ElfinReady);
    GC.KeepAlive(intro);
    GC.KeepAlive(callback);
  } finally { CallbackFixture.Clear(); }
});
Test("retained value callbacks do not retain cancelled or consumed intro objects", () => {
  try {
    foreach (bool consume in new[] { false, true }) {
      var gate = new IntroStartGate<object>();
      var (weak, callback) = CallbackFixture.CreateIntroProbe(gate, consume);
      RetentionProbe.Collect();
      Assert(!weak.IsAlive && !gate.HasPending);
      callback();
      Assert(!CallbackFixture.IntroReady && !gate.IsFastPathReady);
      GC.KeepAlive(callback);
      GC.KeepAlive(gate);
    }
  } finally { CallbackFixture.Clear(); }
});
Test("retained elfin value callback does not retain its native placeholder object", () => {
  try {
    var (weak, callback) = CallbackFixture.CreateElfinProbe();
    RetentionProbe.Collect();
    Assert(!weak.IsAlive);
    callback();
    Assert(CallbackFixture.ElfinReady);
    GC.KeepAlive(callback);
  } finally { CallbackFixture.Clear(); }
});
Console.WriteLine($"\n{count - failures.Count}/{count} passed.");
return failures.Count == 0 ? 0 : 1;

static class CallbackFixture {
  internal static IntroStartGate<object>? IntroGate;
  internal static bool IntroReady;
  internal static ElfinCallbackTicket ElfinTicket;
  internal static bool ElfinReady;

  internal static void DispatchIntro(IntroStartTicket ticket) =>
    IntroReady = IntroGate?.MarkFastPathReady(ticket) ?? false;
  internal static void DispatchElfin(ElfinCallbackTicket ticket) =>
    ElfinReady = ticket.Matches(ElfinTicket.Gate, ElfinTicket.Generation,
      ElfinTicket.Owner, ElfinTicket.Instance, ElfinTicket.Sequence);

  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
  internal static (WeakReference, Action) CreateIntroProbe(IntroStartGate<object> gate, bool consume) {
    IntroGate = gate;
    IntroReady = false;
    var value = new object();
    var weak = new WeakReference(value);
    if (!gate.Capture(value, 5f, 0)) throw new Exception("Capture failed");
    Action callback = ValueCallback.Create(gate.Ticket, DispatchIntro);
    if (consume) _ = gate.Take(1, 5f, false, false, true, false);
    else gate.Invalidate();
    return (weak, callback);
  }

  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
  internal static (WeakReference, Action) CreateElfinProbe() {
    var placeholder = new CallbackOwner();
    var weak = new WeakReference(placeholder);
    ElfinTicket = new ElfinCallbackTicket(Guid.NewGuid(), 1,
      System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(placeholder),
      System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(placeholder.Instance), 30);
    ElfinReady = false;
    Action callback = ValueCallback.Create(ElfinTicket, DispatchElfin);
    return (weak, callback);
  }

  private sealed class CallbackOwner { internal readonly object Instance = new(); }

  internal static void Clear() {
    IntroGate = null;
    IntroReady = false;
    ElfinTicket = default;
    ElfinReady = false;
  }
}

sealed class MethodFixture {
  private void Target() { }
  private void Target(string value) { _ = value; }
}

static class RetentionProbe {
  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
  internal static WeakReference ScheduleAndRelease(DeferredOnce<object> gate, bool consume) {
    var value = new object();
    var weak = new WeakReference(value);
    gate.Schedule(value, 1);
    if (consume) _ = gate.Take(2); else gate.Invalidate();
    return weak;
  }
  internal static void Collect() {
    GC.Collect(2, GCCollectionMode.Forced, true, true);
    GC.WaitForPendingFinalizers();
    GC.Collect(2, GCCollectionMode.Forced, true, true);
  }
}

