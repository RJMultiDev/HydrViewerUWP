// ContractPatcher --list|--patch <assembly>
//
//   --list  : print every AssemblyReference as "REF <name> <version>" (for CI logging/verification)
//   --patch : downgrade the WinRT API-contract references to versions resolvable on
//             Windows 10 19041, write the assembly back, then print the final reference list.
//
// See ContractPatcher.csproj for why this exists.

using Mono.Cecil;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: ContractPatcher (--list|--patch) <assembly>");
    return 2;
}

string mode = args[0];
string path = args[1];
if (!File.Exists(path))
{
    Console.Error.WriteLine($"file not found: {path}");
    return 2;
}

// Load fully into memory: Cecil reads method bodies lazily from the underlying
// stream during Write(), so writing back to the same file path truncates the
// source mid-read (EndOfStreamException). Round-trip through memory instead.
var asm = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(path)));
var module = asm.MainModule;

if (mode == "--list")
{
    foreach (var r in module.AssemblyReferences)
        Console.WriteLine($"REF {r.Name} {r.Version}");
    return 0;
}

if (mode != "--patch")
{
    Console.Error.WriteLine($"unknown mode: {mode}");
    return 2;
}

// Windows 10 19041 contract levels:
//   Windows.Foundation.UniversalApiContract  v10.0.0.0  (exact: 19041 = contract 10)
//   Windows.Foundation.FoundationContract    v3.0.0.0  (conservative floor: 19041 ships >= v3,
//                                                       and contract resolution accepts
//                                                       OS version >= requested version)
var targets = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase)
{
    ["Windows.Foundation.UniversalApiContract"] = new Version(10, 0, 0, 0),
    ["Windows.Foundation.FoundationContract"] = new Version(3, 0, 0, 0),
};

int patched = 0;
foreach (var r in module.AssemblyReferences)
{
    if (targets.TryGetValue(r.Name, out var v) && r.Version != v)
    {
        Console.WriteLine($"PATCH {r.Name} {r.Version} -> {v}");
        r.Version = v;
        patched++;
    }
}

if (patched > 0)
{
    using var outStream = new MemoryStream();
    asm.Write(outStream);
    File.WriteAllBytes(path, outStream.ToArray());
    Console.WriteLine($"WROTE {path} ({patched} reference(s) patched)");
}
else
{
    Console.WriteLine("NOTHING TO PATCH");
}

foreach (var r in module.AssemblyReferences)
    Console.WriteLine($"REF {r.Name} {r.Version}");
return 0;