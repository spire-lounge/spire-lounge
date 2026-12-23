// Binary check of a built mod against a game build (#124): every game method and field the mod's IL calls by
// reference must exist in that game with the same signature. A compile against both branches is not enough — a
// member whose return type changed (the beta's ConnectedPeers: List<…> → IReadOnlyList<…>) compiles either way,
// but a DLL built against one branch throws MissingMethodException on the other the moment that code runs.
//
//   dotnet run --project tools/apicheck -- <game data_sts2_* folder> <mod.dll> [more mod dlls…]
//
// Reads metadata only and prints member names; never writes game code anywhere. Exit code 1 when something is missing.
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

if (args.Length < 2)
{
    Console.WriteLine("usage: apicheck <game data_sts2_* folder> <mod.dll> [more mod dlls…]");
    return 2;
}

string gameDir = args[0];
var gameAssemblies = new[] { "sts2", "GodotSharp", "0Harmony", "Steamworks.NET" };
var game = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); // assembly → "Type::member sig"
foreach (string name in gameAssemblies)
{
    string path = Path.Combine(gameDir, name + ".dll");
    if (File.Exists(path)) game[name] = Definitions(path);
}

int missing = 0;
foreach (string mod in args.Skip(1))
{
    int checkedCount = 0;
    var problems = new SortedSet<string>(StringComparer.Ordinal);
    using var pe = new PEReader(File.OpenRead(mod));
    MetadataReader md = pe.GetMetadataReader();
    var provider = new SigText(md);
    foreach (TypeReferenceHandle th in md.TypeReferences)
    {
        if (SigText.TypeRefName(md, th) is not (string asm, string type) || !game.TryGetValue(asm, out HashSet<string>? defs)) continue;
        checkedCount++;
        if (!defs.Contains(type + "::")) problems.Add(asm + ": type " + type);
    }
    foreach (MemberReferenceHandle h in md.MemberReferences)
    {
        MemberReference mr = md.GetMemberReference(h);
        if (ParentType(md, mr.Parent) is not { } parent || !game.TryGetValue(parent.Assembly, out HashSet<string>? defs)) continue;
        string name = md.GetString(mr.Name);
        string sig = mr.GetKind() == MemberReferenceKind.Method
            ? MethodSig(mr.DecodeMethodSignature(provider, null))
            : mr.DecodeFieldSignature(provider, null);
        checkedCount++;
        string key = parent.Type + "::" + name + " " + sig;
        if (!defs.Contains(key)) problems.Add(parent.Assembly + ": " + key);
    }
    Console.WriteLine($"{Path.GetFileName(mod)}: {checkedCount} game type · member references, {problems.Count} missing in {gameDir}");
    foreach (string p in problems) Console.WriteLine("  MISSING " + p);
    missing += problems.Count;
}
return missing > 0 ? 1 : 0;

static string MethodSig(MethodSignature<string> s) =>
    (s.Header.IsInstance ? "" : "static ") + s.ReturnType + "(" + string.Join(",", s.ParameterTypes) + ")" + (s.GenericParameterCount > 0 ? "`" + s.GenericParameterCount : "");

static HashSet<string> Definitions(string path)
{
    var set = new HashSet<string>(StringComparer.Ordinal);
    using var pe = new PEReader(File.OpenRead(path));
    MetadataReader md = pe.GetMetadataReader();
    var provider = new SigText(md);
    foreach (TypeDefinitionHandle th in md.TypeDefinitions)
    {
        string type = SigText.TypeDefName(md, th);
        set.Add(type + "::"); // the type itself
        TypeDefinition td = md.GetTypeDefinition(th);
        foreach (MethodDefinitionHandle mh in td.GetMethods())
        {
            MethodDefinition m = md.GetMethodDefinition(mh);
            set.Add(type + "::" + md.GetString(m.Name) + " " + MethodSig(m.DecodeSignature(provider, null)));
        }
        foreach (FieldDefinitionHandle fh in td.GetFields())
        {
            FieldDefinition f = md.GetFieldDefinition(fh);
            set.Add(type + "::" + md.GetString(f.Name) + " " + f.DecodeSignature(provider, null));
        }
    }
    return set;
}

static (string Assembly, string Type)? ParentType(MetadataReader md, EntityHandle parent)
{
    switch (parent.Kind)
    {
        case HandleKind.TypeReference:
            return SigText.TypeRefName(md, (TypeReferenceHandle)parent) is var (asm, name) && asm != null ? (asm, name) : null;
        case HandleKind.TypeSpecification:
            // A generic instance (List<T> of a game type …): the member lives on the generic type definition.
            BlobReader br = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
            if (br.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return null;
            br.ReadSignatureTypeCode();
            EntityHandle gen = br.ReadTypeHandle();
            return gen.Kind == HandleKind.TypeReference && SigText.TypeRefName(md, (TypeReferenceHandle)gen) is var (a, n) && a != null ? (a, n) : null;
        default:
            return null;
    }
}

/// <summary>Signatures as text, the same for a definition in the game and a reference in the mod.</summary>
sealed class SigText : ISignatureTypeProvider<string, object?>
{
    private readonly MetadataReader _md;

    public SigText(MetadataReader md) => _md = md;

    public static string TypeDefName(MetadataReader md, TypeDefinitionHandle h)
    {
        TypeDefinition t = md.GetTypeDefinition(h);
        string name = md.GetString(t.Name);
        if (t.GetDeclaringType() is { IsNil: false } outer) return TypeDefName(md, outer) + "/" + name;
        string ns = md.GetString(t.Namespace);
        return ns.Length > 0 ? ns + "." + name : name;
    }

    public static (string? Assembly, string Name) TypeRefName(MetadataReader md, TypeReferenceHandle h)
    {
        TypeReference t = md.GetTypeReference(h);
        string name = md.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            (string? asm, string outer) = TypeRefName(md, (TypeReferenceHandle)t.ResolutionScope);
            return (asm, outer + "/" + name);
        }
        string ns = md.GetString(t.Namespace);
        string full = ns.Length > 0 ? ns + "." + name : name;
        string? assembly = t.ResolutionScope.Kind == HandleKind.AssemblyReference
            ? md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)t.ResolutionScope).Name)
            : null;
        return (assembly, full);
    }

    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => TypeDefName(reader, handle);
    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => TypeRefName(reader, handle).Name;
    public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetPinnedType(string elementType) => elementType;
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(",", typeArguments) + ">";
    public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
    public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
}
