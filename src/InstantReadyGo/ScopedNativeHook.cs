using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Common;
using MelonLoader;

namespace InstantReadyGo;

// Only used after exact game and MelonLoader hashes pass. All roots belong to this instance.
internal sealed class ScopedNativeHook<T> where T : Delegate {
  private static readonly Action<IntPtr, IntPtr> attach = Operation("NativeHookAttachDirect");
  private static readonly Action<IntPtr, IntPtr> detach = Operation("NativeHookDetachDirect");
  private readonly T callbackRoot;
  private readonly IntPtr target;
  private readonly IntPtr callback;
  private T? trampoline;
  private readonly byte[] originalEntry = new byte[16];
  private readonly byte[] currentEntry = new byte[16];
  internal bool IsAttached { get; private set; }
  internal T Original => IsAttached && trampoline != null ? trampoline :
    throw new InvalidOperationException("Native startup hook has no live trampoline.");

  internal ScopedNativeHook(MethodBase method, T handler) {
    if (typeof(T).GetCustomAttribute<UnmanagedFunctionPointerAttribute>()?.CallingConvention != CallingConvention.Cdecl)
      throw new NotSupportedException("Startup hooks require explicit Cdecl delegates.");
    target = NativePointer(method);
    callbackRoot = handler;
    // Never pass a raw managed MethodHandle: Marshal creates the CoreCLR reverse-P/Invoke stub.
    callback = Marshal.GetFunctionPointerForDelegate(handler);
  }

  private static Action<IntPtr, IntPtr> Operation(string name) {
    var type = typeof(MelonMod).Assembly.GetType("MelonLoader.InternalUtils.BootstrapInterop", true)!;
    var method = type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic,
      null, [typeof(IntPtr), typeof(IntPtr)], null) ?? throw new MissingMethodException(type.FullName, name);
    if (method.ReturnType != typeof(void)) throw new InvalidOperationException($"Unsupported loader operation: {name}.");
    return method.CreateDelegate<Action<IntPtr, IntPtr>>();
  }

  private static IntPtr NativePointer(MethodBase method) {
    var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(method) ??
      throw new MissingFieldException($"Native MethodInfo missing for {method.Name}.");
    var metadata = (IntPtr)(field.GetValue(null) ?? IntPtr.Zero);
    if (metadata == IntPtr.Zero) throw new InvalidOperationException($"Native MethodInfo is null: {method.Name}.");
    // Unity 2019 MethodInfo begins with methodPointer; file verification precedes construction.
    var pointer = Marshal.ReadIntPtr(metadata);
    if (pointer == IntPtr.Zero) throw new InvalidOperationException($"Native method pointer is null: {method.Name}.");
    return pointer;
  }

  internal unsafe void Install() {
    if (IsAttached) return;
    Marshal.Copy(target, originalEntry, 0, originalEntry.Length);
    IsAttached = true; // Include a partial native attach in rollback.
    IntPtr original = target;
    // The ordinary loader facade snapshots CLR on every call and caches delegates globally.
    // Our Cdecl Marshal stub is already valid; the pinned native pair avoids both side effects.
    attach((IntPtr)(&original), callback);
    if (original == IntPtr.Zero || original == target || EntryMatches())
      throw new InvalidOperationException("Native startup hook did not install a trampoline.");
    trampoline = Marshal.GetDelegateForFunctionPointer<T>(original);
    GC.KeepAlive(callbackRoot);
  }

  internal unsafe bool Remove() {
    if (!IsAttached) return true;
    if (!EntryMatches()) {
      IntPtr original = target;
      detach((IntPtr)(&original), callback);
    }
    if (!EntryMatches()) return false;
    IsAttached = false;
    trampoline = null;
    GC.KeepAlive(callbackRoot);
    return true;
  }

  private bool EntryMatches() {
    Marshal.Copy(target, currentEntry, 0, currentEntry.Length);
    return originalEntry.AsSpan().SequenceEqual(currentEntry);
  }
}
