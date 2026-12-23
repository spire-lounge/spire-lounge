using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace RefShell.Core;

/// <summary>What <see cref="Shell.Strip"/> removed from one assembly.</summary>
public sealed record ShellStats(
    string Name, int Methods, int Bodies, int KeptTiny, int Resources, int FieldData, int DebugEntries, int UserStringBytes);

/// <summary>
/// Turns a managed assembly into an API shell, in place: the metadata (types, members, signatures, fields, constants,
/// attributes) stays byte for byte — the C# compiler reads only that — and everything else that is the game's
/// is zeroed:
/// <list type="bullet">
/// <item>every method body becomes <c>ldnull; throw</c> (a body of one opcode — <c>ret</c> — is left: nothing to hide),</item>
/// <item>embedded resources (length kept), static data blobs (field RVA), debug directory records (PDB path, embedded PDB),</item>
/// <item>the user-string heap (string literals the bodies used).</item>
/// </list>
/// Patching in place keeps every table and offset valid without rewriting the file. ReadyToRun (native code)
/// and mixed-mode images are refused: their native code could not be removed this way.
/// </summary>
public static class Shell
{
    // Tiny header for 2 bytes of IL ((2 << 2) | CorILMethod_TinyFormat), then ldnull, throw.
    static readonly byte[] ThrowNull = { 0x0A, 0x14, 0x7A };

    /// <summary>True when <paramref name="image"/> is a managed assembly (has a CLI header and metadata).</summary>
    public static bool IsManaged(byte[] image)
    {
        try
        {
            using var pe = new PEReader(ImmutableArray.Create(image));
            return pe.HasMetadata && pe.GetMetadataReader().IsAssembly;
        }
        catch (BadImageFormatException) { return false; }
    }

    /// <summary>Returns the shell of <paramref name="image"/> (a new array; the input is not changed).</summary>
    public static (byte[] Shell, ShellStats Stats) Strip(byte[] image)
    {
        using var pe = new PEReader(ImmutableArray.Create(image));
        if (!pe.HasMetadata) throw new BadImageFormatException("not a managed assembly");
        CorHeader cor = pe.PEHeaders.CorHeader!;
        if (cor.ManagedNativeHeaderDirectory.Size != 0)
            throw new BadImageFormatException("ReadyToRun image: its native code cannot be stripped");
        if ((cor.Flags & CorFlags.ILOnly) == 0)
            throw new BadImageFormatException("mixed-mode image (not IL only)");

        MetadataReader md = pe.GetMetadataReader();
        byte[] o = (byte[])image.Clone();
        string name = md.GetString(md.GetAssemblyDefinition().Name);

        // 1. Method bodies. Sizes come from the original image, so bodies shared by several methods are fine.
        int methods = 0, bodies = 0, keptTiny = 0;
        var done = new HashSet<int>();
        foreach (MethodDefinitionHandle h in md.MethodDefinitions)
        {
            methods++;
            int rva = md.GetMethodDefinition(h).RelativeVirtualAddress;
            if (rva == 0 || !done.Add(rva)) continue;
            int size = pe.GetMethodBody(rva).Size;
            int at = Offset(pe, rva);
            if (size < ThrowNull.Length) { keptTiny++; continue; }
            ThrowNull.CopyTo(o, at);
            Array.Clear(o, at + ThrowNull.Length, size - ThrowNull.Length);
            bodies++;
        }

        // 2. Embedded resources: [int32 length][bytes] each, from the CLI header's resource directory.
        int resources = 0;
        foreach (ManifestResourceHandle h in md.ManifestResources)
        {
            ManifestResource r = md.GetManifestResource(h);
            if (!r.Implementation.IsNil) continue; // lives in another file
            int at = Offset(pe, cor.ResourcesDirectory.RelativeVirtualAddress) + (int)r.Offset;
            int length = BitConverter.ToInt32(o, at);
            Array.Clear(o, at + 4, length);
            resources++;
        }

        // 3. Static data (array initialisers and the like): fields with an RVA. Size from the field's type.
        int fieldData = 0;
        foreach (FieldDefinitionHandle h in md.FieldDefinitions)
        {
            FieldDefinition f = md.GetFieldDefinition(h);
            int rva = f.GetRelativeVirtualAddress();
            if (rva == 0) continue;
            int size = FieldDataSize(md, f);
            if (size <= 0) continue;
            Array.Clear(o, Offset(pe, rva), size);
            fieldData++;
        }

        // 4. Debug directory records (CodeView PDB path, embedded PDB, checksums): data only, entries stay.
        int debug = 0;
        foreach (DebugDirectoryEntry e in pe.ReadDebugDirectory())
        {
            if (e.DataSize == 0 || e.DataPointer == 0) continue;
            Array.Clear(o, e.DataPointer, e.DataSize);
            debug++;
        }

        // 5. User strings (#US): all zero reads as empty entries; the first byte is zero already.
        int usAt = pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.UserString);
        int usSize = md.GetHeapSize(HeapIndex.UserString);
        if (usSize > 1) Array.Clear(o, usAt + 1, usSize - 1);

        return (o, new ShellStats(name, methods, bodies, keptTiny, resources, fieldData, debug, Math.Max(0, usSize - 1)));
    }

    static int Offset(PEReader pe, int rva)
    {
        foreach (SectionHeader s in pe.PEHeaders.SectionHeaders)
        {
            int span = Math.Max(s.VirtualSize, s.SizeOfRawData);
            if (rva >= s.VirtualAddress && rva < s.VirtualAddress + span)
                return s.PointerToRawData + (rva - s.VirtualAddress);
        }
        throw new BadImageFormatException($"RVA 0x{rva:X} is in no section");
    }

    /// <summary>Bytes behind a field RVA: a primitive's size, or the explicit size of a value type defined here.
    /// 0 when unknown (the data is then left — it never happens in compiler output).</summary>
    static int FieldDataSize(MetadataReader md, FieldDefinition f)
    {
        BlobReader b = md.GetBlobReader(f.Signature);
        if (b.ReadSignatureHeader().Kind != SignatureKind.Field) return 0;
        switch (b.ReadSignatureTypeCode())
        {
            case SignatureTypeCode.Boolean: case SignatureTypeCode.SByte: case SignatureTypeCode.Byte: return 1;
            case SignatureTypeCode.Char: case SignatureTypeCode.Int16: case SignatureTypeCode.UInt16: return 2;
            case SignatureTypeCode.Int32: case SignatureTypeCode.UInt32: case SignatureTypeCode.Single: return 4;
            case SignatureTypeCode.Int64: case SignatureTypeCode.UInt64: case SignatureTypeCode.Double: return 8;
            case SignatureTypeCode.TypeHandle:
                EntityHandle t = b.ReadTypeHandle();
                if (t.Kind != HandleKind.TypeDefinition) return 0;
                return md.GetTypeDefinition((TypeDefinitionHandle)t).GetLayout().Size;
            default: return 0;
        }
    }

    /// <summary>Every method body in <paramref name="image"/> is <c>ldnull; throw</c> or a single opcode,
    /// and the user-string heap is empty. The check the tool runs on each shell it writes.</summary>
    public static IReadOnlyList<string> Problems(byte[] image)
    {
        var problems = new List<string>();
        using var pe = new PEReader(ImmutableArray.Create(image));
        MetadataReader md = pe.GetMetadataReader();
        foreach (MethodDefinitionHandle h in md.MethodDefinitions)
        {
            MethodDefinition m = md.GetMethodDefinition(h);
            if (m.RelativeVirtualAddress == 0) continue;
            MethodBodyBlock body = pe.GetMethodBody(m.RelativeVirtualAddress);
            byte[] il = body.GetILBytes()!;
            bool ok = il.Length <= 1 || (il.Length == 2 && il[0] == 0x14 && il[1] == 0x7A);
            if (!ok) problems.Add($"body left: {md.GetString(md.GetTypeDefinition(m.GetDeclaringType()).Name)}.{md.GetString(m.Name)}");
        }
        int usAt = pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.UserString);
        int usSize = md.GetHeapSize(HeapIndex.UserString);
        for (int i = 0; i < usSize; i++)
            if (image[usAt + i] != 0) { problems.Add("user strings left"); break; }
        return problems;
    }

    /// <summary>Assemblies a shell keeps: managed, and not part of the .NET runtime (which the SDK's targeting pack
    /// gives the compiler anyway). Case-insensitive file name test.</summary>
    public static bool IsGameAssemblyName(string fileName)
    {
        if (!fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return false;
        string n = fileName[..^4];
        if (n.StartsWith("System.", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (string runtime in new[] { "System", "mscorlib", "netstandard", "WindowsBase" })
            if (n.Equals(runtime, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
