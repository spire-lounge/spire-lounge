using System;
using System.IO;
using System.Linq;
using RefShell.Core;

// API shells (#126) — run it with scripts/refs.ps1, which picks the folders and writes meta.txt.
//
//   refshell <game data folder> <empty output folder>
//
// Writes a shell (Core/Shell.cs) of every managed, non-runtime assembly in the game's data folder, checks each one,
// and prints what it removed. Writes nothing but <output folder>/*.dll.

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: refshell <game data folder> <empty output folder>");
    return 2;
}
string src = args[0], dst = args[1];
if (!File.Exists(Path.Combine(src, "sts2.dll")))
{
    Console.Error.WriteLine($"sts2.dll not found in {src}");
    return 2;
}
if (Directory.Exists(dst) && Directory.EnumerateFileSystemEntries(dst).Any())
{
    Console.Error.WriteLine($"output folder is not empty: {dst}");
    return 2;
}
Directory.CreateDirectory(dst);

int written = 0;
foreach (string path in Directory.EnumerateFiles(src, "*.dll").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
{
    string file = Path.GetFileName(path);
    if (!Shell.IsGameAssemblyName(file)) continue;
    byte[] image = File.ReadAllBytes(path);
    if (!Shell.IsManaged(image)) continue; // native (steam_api64, coreclr, …)
    (byte[] shell, ShellStats s) = Shell.Strip(image);
    var problems = Shell.Problems(shell);
    if (problems.Count > 0)
    {
        Console.Error.WriteLine($"{file}: shell check failed: {string.Join("; ", problems.Take(5))}");
        return 1;
    }
    File.WriteAllBytes(Path.Combine(dst, file), shell);
    written++;
    Console.WriteLine($"  {file,-28} {s.Bodies,6} bodies stripped ({s.Methods} methods, {s.KeptTiny} one-opcode kept), " +
                      $"{s.Resources} resource(s), {s.FieldData} data blob(s), {s.DebugEntries} debug record(s), {s.UserStringBytes:N0} B strings");
}
if (written == 0 || !File.Exists(Path.Combine(dst, "sts2.dll")))
{
    Console.Error.WriteLine("no shell written for sts2.dll");
    return 1;
}
Console.WriteLine($"{written} shell(s) in {dst}");
return 0;
