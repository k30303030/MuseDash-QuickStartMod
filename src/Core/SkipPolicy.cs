namespace InstantReadyGo.Core;

public static class GameBuildPolicy {
  public const string Version = "6.8.0";
  public static bool IsSupported(string version) => version == Version;
}

public readonly record struct Settings(bool Enabled, bool SkipStageIntro, bool SkipResumeCountdown);
public readonly record struct BattleContext(bool Compatible, bool GameScene, bool Tutorial,
  bool SpecialMode, bool Focused, bool Dead);

public static class SkipPolicy {
  public static bool Supports(BattleContext c) => c.Compatible && c.GameScene &&
    !c.Tutorial && !c.SpecialMode && c.Focused && !c.Dead;
  public static bool SupportsIntro(BattleContext c) => c.Compatible && c.GameScene &&
    !c.Tutorial && !c.SpecialMode && !c.Dead;
  public static bool Intro(Settings s, BattleContext c) => s.Enabled && s.SkipStageIntro && SupportsIntro(c);
  public static bool Resume(Settings s, BattleContext c) => s.Enabled && s.SkipResumeCountdown && Supports(c);
  public static bool ReadyToStart(bool paused, bool started, bool dead) => !paused && !started && !dead;
  // In the native game, Pause sets isInGame=false. Only isPause controls resume eligibility.
  public static bool ReadyToResume(bool paused, bool dead) => paused && !dead;
  public static bool HasForeignPatch(IEnumerable<string> owners, string self) => owners.Any(owner => owner != self);
}

public readonly record struct IntroStartTicket(Guid Gate, long Generation, long Transaction);
public readonly record struct ElfinCallbackTicket(Guid Gate, long Generation, nint Owner, nint Instance, nint Sequence) {
  public bool Matches(Guid gate, long generation, nint owner, nint instance, nint sequence) =>
    Gate == gate && Generation == generation && Owner == owner && Instance == instance &&
    Sequence == sequence && owner != 0 && instance != 0 && sequence != 0;
}

// A separate closure factory keeps native delegates from capturing their caller's frame/job.
public static class ValueCallback {
  public static Action Create<T>(T ticket, Action<T> dispatch) where T : struct => () => dispatch(ticket);
}

public sealed class IntroStartGate<T> where T : class {
  private readonly DeferredOnce<T> pending = new();
  private readonly Guid identity = Guid.NewGuid();
  private long transaction;
  private float deadline;
  private bool fastPathReady;
  private bool fallbackOnly;
  public T? Pending => pending.Pending;
  public bool HasPending => pending.HasPending;
  public bool IsFastPathReady => fastPathReady && !fallbackOnly;
  public bool IsFallbackOnly => fallbackOnly;
  public long Generation => pending.Generation;
  public IntroStartTicket Ticket => new(identity, Generation, transaction);

  public void Invalidate() {
    pending.Invalidate();
    deadline = 0f;
    fastPathReady = fallbackOnly = false;
  }

  public bool Capture(T value, float fallbackAt, int frame) {
    if (!pending.Schedule(value, frame)) return false;
    transaction++;
    deadline = fallbackAt;
    fastPathReady = fallbackOnly = false;
    return true;
  }

  public bool MarkFastPathReady(T value) {
    if (!pending.HasPending || fallbackOnly || !ReferenceEquals(pending.Pending, value)) return false;
    fastPathReady = true;
    return true;
  }

  public bool MarkFastPathReady(IntroStartTicket ticket) {
    if (!pending.HasPending || fallbackOnly || ticket != Ticket) return false;
    fastPathReady = true;
    return true;
  }

  public void PreserveForFallback() {
    if (pending.HasPending) { fallbackOnly = true; fastPathReady = false; }
  }

  public T? Take(int frame, float now, bool markersReady, bool characterReady, bool focused, bool paused,
      bool elfinReady = true) {
    bool fallback = now >= deadline;
    if (!IntroStartPolicy.CanStart(markersReady, characterReady && elfinReady, IsFastPathReady, fallback, focused, paused))
      return null;
    return pending.Take(frame);
  }
}

public static class ElfinIntroPolicy {
  public static bool Eligible(Settings settings, BattleContext context, bool skipEntrance,
      bool introAvailable, bool entranceAvailable, bool elfinAvailable) =>
    SkipPolicy.Intro(settings, context) && skipEntrance && introAvailable && entranceAvailable && elfinAvailable;

  public static bool ShouldShorten(bool featureEnabled, bool inMatchingStart, bool sequenceMatches,
      bool alreadyShortened, float interval) =>
    featureEnabled && inMatchingStart && sequenceMatches && !alreadyShortened &&
    float.IsFinite(interval) && Math.Abs(interval - 2.5f) <= 0.001f;
}

// One synchronous native construction scope. Only its first created sequence and first
// interval are candidates; a second factory call makes the scope ambiguous and inert.
public sealed class ElfinSequenceScope(bool eligible) {
  public nint Sequence { get; private set; }
  public bool Shortened { get; private set; }
  public void Enable() => eligible = true;
  private int factories;
  private int intervals;
  private int callbacks;
  public bool ObserveCallback(nint sequence) {
    if (sequence == 0 || sequence != Sequence || factories != 1 || !Shortened) return false;
    callbacks++;
    return callbacks == 2;
  }
  public void ObserveSequence(nint sequence) {
    factories++;
    if (factories == 1) Sequence = sequence;
  }
  public bool TryShorten(nint sequence, float interval) {
    if (sequence == 0 || sequence != Sequence) return false;
    intervals++;
    if (!ElfinIntroPolicy.ShouldShorten(eligible, factories == 1 && intervals == 1,
        sequence == Sequence, Shortened, interval)) return false;
    Shortened = true;
    return true;
  }
}

// A failed/ambiguous accelerated entrance blocks only early release, until the song's
// existing deadline fallback. Never forget that failure merely because a retry expired.
public sealed class ElfinBattleGate {
  private readonly HashSet<nint> owners = new();
  public Guid Identity { get; } = Guid.NewGuid();
  public long Generation { get; private set; }
  public bool Failed { get; private set; }
  public bool RegisterOwner(nint owner) {
    if (owner != 0 && owners.Add(owner)) return true;
    Failed = true;
    return false;
  }
  public bool Ready(int pendingCount) => pendingCount == 0 && !Failed;
  public void Fail() => Failed = true;
  public void Invalidate() { Generation++; owners.Clear(); Failed = false; }
}

// This ticket is the production callback/retry state, tied to the battle and native objects.
public sealed class ElfinIntroGate(long generation, nint owner, nint instance, nint sequence, float deadline) {
  public bool Visible { get; private set; }
  public bool Completed { get; private set; }
  private bool invalid;
  private int preparedFrame = -1;
  public bool Matches(long currentGeneration, nint currentOwner, nint currentInstance) =>
    !invalid && generation == currentGeneration && owner == currentOwner && instance == currentInstance;
  public bool MarkVisible(long currentGeneration, nint currentOwner, nint currentInstance) {
    if (Visible || Completed || sequence == 0 ||
        !Matches(currentGeneration, currentOwner, currentInstance)) return false;
    Visible = true;
    return true;
  }
  public bool Expired(float now) => !float.IsFinite(now) || now >= deadline;
  public bool CanPrepare(long currentGeneration, nint currentOwner, nint currentInstance,
      float now, bool focused, bool paused) =>
    Visible && !Completed && preparedFrame < 0 && !Expired(now) && focused && !paused &&
    Matches(currentGeneration, currentOwner, currentInstance);
  public void MarkPrepared(int frame) { if (Visible && !invalid && preparedFrame < 0) preparedFrame = frame; }
  // Allow a normal SkeletonMecanim frame after Animator sampling, without invoking Spine twice.
  public bool TryComplete(int frame) {
    if (invalid || Completed || preparedFrame < 0 || frame <= preparedFrame) return false;
    Completed = true;
    return true;
  }
  public void Invalidate() => invalid = true;
}

public sealed class IntroProbeThrottle(float intervalSeconds) {
  private float nextProbeAt;
  public bool TryAcquire(float now) {
    if (now < nextProbeAt) return false;
    nextProbeAt = now + intervalSeconds;
    return true;
  }
  public void Reset() => nextProbeAt = 0f;
}

public static class IntroStartPolicy {
  public static bool BattleScene(string ownerScene) => ownerScene == "GameMain";
  public static bool CanRelease(bool markersReady, bool girlReady, bool originalDeadlineReached) =>
    (markersReady && girlReady) || originalDeadlineReached;
  public static bool CanStart(bool markersReady, bool girlReady, bool fastPathReady,
      bool originalDeadlineReached, bool focused, bool paused) =>
    focused && !paused && (originalDeadlineReached || markersReady && girlReady && fastPathReady);

  public static bool VerifiedMarkers(string controller, bool active, bool road, bool air, bool standby) =>
    (controller == "HitPoints" || controller == "HitPointsS05") && active && road && air && standby;

  public static bool Ready(bool sameBattle, bool allowed, bool paused, bool started, bool dead,
      bool girlActive, bool comingOut) => sameBattle && allowed &&
    SkipPolicy.ReadyToStart(paused, started, dead) && girlActive && !comingOut;
}

public static class IntroDelayPolicy {
  public const int ExpectedCalls = 2;
  public const float MinimumSongDelay = 0.0001f;
  // Leave a short asynchronous window for role activation and coroutine completion.
  // This is not the original multi-second intro or song-to-girl gap.
  public const float FastSongDelay = 0.1f;

  public static float SongDelay(float songDelay, float girlDelay, bool skipEntrance) {
    if (skipEntrance) return FastSongDelay;
    float relative = songDelay - girlDelay;
    return float.IsFinite(relative) && relative > MinimumSongDelay ? relative : MinimumSongDelay;
  }
}

// No Unity/IL2CPP dependencies: stale, repeated and reentrant callbacks are tested offline.
public sealed class DeferredOnce<T> where T : class {
  private T? pending;
  private long generation;
  private long scheduledGeneration;
  private int scheduledFrame;
  public bool HasPending => pending != null;
  public T? Pending => pending;
  public long Generation => generation;

  public void Invalidate() {
    generation++;
    pending = null;
  }

  public bool Schedule(T value, int frame) {
    if (pending != null) return false;
    pending = value;
    scheduledFrame = frame;
    scheduledGeneration = generation;
    return true;
  }

  public T? Take(int frame) {
    if (pending == null || frame <= scheduledFrame) return null;
    var result = scheduledGeneration == generation ? pending : null;
    pending = null; // Consume BEFORE callbacks, including callbacks that reenter this object.
    return result;
  }
}
