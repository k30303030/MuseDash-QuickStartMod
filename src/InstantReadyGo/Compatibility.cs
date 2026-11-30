using System.Reflection;
using System.Runtime.InteropServices;
using InstantReadyGo.Core;

namespace InstantReadyGo;

internal static class Compatibility {
  internal const string HarmonyId = "local.InstantReadyGo.1";

  internal static void Validate(string root) {
    if (!OperatingSystem.IsWindows()) throw new NotSupportedException("Expected Muse Dash on Windows.");
    GameBuildPolicy.Validate(root, RuntimeInformation.ProcessArchitecture);
  }

  internal static bool Conflicts(IEnumerable<MethodBase> targets, Action<string> warn) {
    foreach (var target in targets) {
      var info = HarmonyLib.Harmony.GetPatchInfo(target);
      if (info == null) continue;
      // Even a postfix may start or resume a battle. Unknown owners fail closed.
      var unsafeOwners = info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
        .Where(p => p.owner != HarmonyId).Select(p => p.owner).Distinct().ToArray();
      if (!SkipPolicy.HasForeignPatch(unsafeOwners, HarmonyId)) continue;
      warn($"Conflicting patch on {target.DeclaringType?.Name}.{target.Name}: {string.Join(", ", unsafeOwners)}. Feature disabled.");
      return true;
    }
    return false;
  }
}
