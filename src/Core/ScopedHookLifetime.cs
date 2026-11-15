namespace InstantReadyGo.Core;

public sealed record HookOperation(Action Install, Func<bool> Remove);

// Main-thread startup leases. Exit only requests retirement; removal occurs at a safe Update boundary.
public sealed class ScopedHookLifetime(HookOperation[] hooks, Action<Exception> onError) {
  private readonly bool[] installed = new bool[hooks.Length];
  public int Depth { get; private set; }
  public bool Failed { get; private set; }
  public bool RetirementRequested { get; private set; }
  public bool HasInstalled => installed.Any(value => value);

  public bool TryEnter() {
    if (Failed) return false;
    try {
      for (int i = 0; i < hooks.Length; i++) {
        if (installed[i]) continue;
        installed[i] = true; // Include partial installation in rollback.
        hooks[i].Install();
      }
      Depth++;
      RetirementRequested = true;
      return true;
    } catch (Exception ex) {
      Failed = true;
      onError(ex);
      RemoveInstalled();
      RetirementRequested = false; // A failed removal is retried on shutdown, not every frame.
      return false;
    }
  }

  public void Exit() {
    if (Depth <= 0) throw new InvalidOperationException("Unbalanced startup hook lease.");
    Depth--;
    RetirementRequested = true;
  }

  public bool TryRetire(bool safe) {
    if (!RetirementRequested || !safe || Depth != 0) return false;
    RetirementRequested = false;
    return RemoveInstalled();
  }

  public bool Shutdown(bool safe) {
    Failed = true;
    RetirementRequested = false;
    return safe && Depth == 0 && RemoveInstalled();
  }

  private bool RemoveInstalled() {
    bool success = true;
    for (int i = hooks.Length - 1; i >= 0; i--) {
      if (!installed[i]) continue;
      try {
        if (!hooks[i].Remove()) throw new InvalidOperationException($"Startup hook {i} did not restore its entry point.");
        installed[i] = false;
      } catch (Exception ex) {
        success = false;
        Failed = true;
        onError(ex);
      }
    }
    return success;
  }
}
