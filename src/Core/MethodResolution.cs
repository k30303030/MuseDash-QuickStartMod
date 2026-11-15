using System.Reflection;

namespace InstantReadyGo.Core;

public static class ExactMethodResolver {
  private const BindingFlags AllMethods = BindingFlags.Public | BindingFlags.NonPublic |
    BindingFlags.Instance | BindingFlags.Static;

  public static MethodInfo Require(Type type, string name, params Type[] parameterTypes) {
    var method = type.GetMethod(name, AllMethods, binder: null, parameterTypes, modifiers: null);
    if (method != null) return method;
    var parameters = string.Join(", ", parameterTypes.Select(type => type.FullName ?? type.Name));
    throw new MissingMethodException($"{type.FullName}.{name}({parameters})");
  }
}

public static class FeatureInitializer {
  public static bool Try(Action initialize, Action<Exception> onFailure) {
    try {
      initialize();
      return true;
    } catch (Exception ex) {
      onFailure(ex);
      return false;
    }
  }
}
