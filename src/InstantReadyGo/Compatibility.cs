using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using InstantReadyGo.Core;

namespace InstantReadyGo;

internal static class Compatibility {
  internal const string NativeHash = "3B57F5E6F28026AA8493C43A3180C321DEE6D13C7F029F9D8558B9DCFE0C906F";
  internal const string MetadataHash = "0CC544639F8FCA17ABEB208D81D2FDD2665D47F5DD24F76ADF09D3F532CB759F";
  internal const string HarmonyId = "local.InstantReadyGo.1";
  internal const string LoaderHash = "BDD43DC0F3893C208C95389B863AB61C967AE14204DA0DD8051647E754C8709B";

  internal static void Validate(string root, string version) {
    if (!Environment.Is64BitProcess || !GameBuildPolicy.IsSupported(version))
      throw new NotSupportedException($"Expected Muse Dash {GameBuildPolicy.Version} x64; got {version}.");
    CheckHash(Path.Combine(root, "GameAssembly.dll"), NativeHash);
    CheckHash(Path.Combine(root, "MuseDash_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), MetadataHash);
    CheckHash(Path.Combine(root, "MelonLoader", "net6", "MelonLoader.dll"), LoaderHash);
  }

  private static void CheckHash(string file, string expected) {
    using var stream = File.OpenRead(file);
    using var sha = SHA256.Create();
    if (Convert.ToHexString(sha.ComputeHash(stream)) != expected)
      throw new NotSupportedException($"Unverified game file: {Path.GetFileName(file)}. No patches enabled.");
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
