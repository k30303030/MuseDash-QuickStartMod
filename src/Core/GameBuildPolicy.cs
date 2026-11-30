using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace InstantReadyGo.Core;

internal static class GameBuildPolicy {
  // For diagnostics only; the display version is not part of the trust decision.
  internal const string ReferenceVersion = "6.9.0";
  internal const string NativeHash = "A405ADA95A66986AFC1DAC95D109CF288A02483151B3298C57EF72223A073A29";
  internal const string MetadataHash = "02E56108A578AA3EDDD5EBBC2BF15DA3D71B4743F95122DCE6BC44979C4C18ED";
  internal const string PlayerHash = "F1C7F4F38D49533D2CC0DDA02A2779ED2DDA6EB9BF2818CA5AF6128CCEF2D2FC";
  internal const string BootstrapHash = "0CE7A4E530C7F83F172A2C44AED45EEDB3BDCF06B83760F143A0FBA6885FA929";
  internal const string LoaderHash = "BDD43DC0F3893C208C95389B863AB61C967AE14204DA0DD8051647E754C8709B";

  internal static void Validate(string root, Architecture architecture) {
    if (architecture != Architecture.X64)
      throw new NotSupportedException($"Expected Muse Dash Windows x64; got {architecture}.");
    VerifyFile(root, "GameAssembly.dll", NativeHash);
    VerifyFile(root, "MuseDash_Data/il2cpp_data/Metadata/global-metadata.dat", MetadataHash);
    VerifyFile(root, "UnityPlayer.dll", PlayerHash);
    VerifyFile(root, "version.dll", BootstrapHash);
    VerifyFile(root, "MelonLoader/net6/MelonLoader.dll", LoaderHash);
  }

  internal static void VerifyFile(string root, string relativePath, string expectedHash) {
    try {
      using var stream = File.OpenRead(Path.Combine(root, relativePath));
      using var sha = SHA256.Create();
      if (Convert.ToHexString(sha.ComputeHash(stream)) == expectedHash) return;
    } catch (IOException ex) {
      throw new NotSupportedException($"Cannot verify {relativePath}. No patches enabled.", ex);
    } catch (UnauthorizedAccessException ex) {
      throw new NotSupportedException($"Cannot verify {relativePath}. No patches enabled.", ex);
    }
    throw new NotSupportedException($"Unverified file: {relativePath}. No patches enabled.");
  }
}
