using Mono.Cecil;

using var assembly = AssemblyDefinition.ReadAssembly(args[0]);
IEnumerable<TypeDefinition> All(IEnumerable<TypeDefinition> types) {
  foreach (var t in types) {
    yield return t;
    foreach (var n in All(t.NestedTypes)) yield return n;
  }
}
if (args.Contains("--map")) {
  var result = new List<object>();
  foreach (var t in All(assembly.MainModule.Types)) foreach (var m in t.Methods) {
    var a = m.CustomAttributes.FirstOrDefault(x => x.AttributeType.Name == "AddressAttribute");
    if (a != null) result.Add(new { name = m.FullName, attributes = a.Fields.ToDictionary(x => x.Name, x => x.Argument.Value.ToString()) });
  }
  Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
  return;
}
foreach (var t in All(assembly.MainModule.Types)) {
  if (args.Length > 1 && !t.FullName.Contains(args[1], StringComparison.OrdinalIgnoreCase)) continue;
  Console.WriteLine($"TYPE {t.FullName}");
  foreach (var a in t.CustomAttributes) Print(a);
  foreach (var f in t.Fields) {
    Console.WriteLine($" FIELD {f.FullName}");
    foreach (var a in f.CustomAttributes) Print(a);
  }
  if (args.Contains("--properties"))
    foreach (var p in t.Properties) Console.WriteLine($" PROPERTY {p.FullName}");
  foreach (var m in t.Methods) {
    Console.WriteLine($" METHOD {m.FullName}");
    foreach (var a in m.CustomAttributes) Print(a);
    if (m.HasBody && args.Contains("--il"))
      foreach (var i in m.Body.Instructions) Console.WriteLine($"   {i}");
  }
}
void Print(CustomAttribute a) {
  try {
    Console.WriteLine($"  ATTR {a.AttributeType.FullName} ({string.Join(",", a.ConstructorArguments.Select(x => x.Value))}) {string.Join(" ", a.Fields.Select(x => x.Name + "=" + x.Argument.Value))} {string.Join(" ", a.Properties.Select(x => x.Name + "=" + x.Argument.Value))}");
  } catch { Console.WriteLine($"  ATTR {a.AttributeType.FullName} blob={Convert.ToHexString(a.GetBlob())}"); }
}
