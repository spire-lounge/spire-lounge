using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using RefShell.Core;
using Xunit;

namespace RefShell.Tests;

/// <summary>Members the shell must keep (names, signatures, constants) or empty (literals, data).</summary>
public static class Fixture
{
    public const int Answer = 4242;
    public const string Greeting = "kept-constant-greeting";
    public static readonly byte[] Table = { 0xDE, 0xAD, 0xBE, 0xEF, 0x13, 0x37, 0x42, 0x99, 0xCA, 0xFE, 0xBA, 0xBE, 0x0B, 0xAD, 0xF0, 0x0D };
    public static string Secret() => "refshell-secret-literal";
    public static int Add(int a, long b) => a + (int)b;
}

public class ShellTests
{
    static byte[] Self() => File.ReadAllBytes(typeof(ShellTests).Assembly.Location);

    static bool Contains(byte[] haystack, byte[] needle) =>
        Enumerable.Range(0, haystack.Length - needle.Length + 1).Any(i => haystack.AsSpan(i, needle.Length).SequenceEqual(needle));

    [Fact]
    public void Strips_bodies_literals_resources_and_data()
    {
        byte[] image = Self();
        byte[] before = (byte[])image.Clone();
        Assert.True(Contains(image, Encoding.Unicode.GetBytes("refshell-secret-literal")));
        Assert.True(Contains(image, Fixture.Table));
        Assert.True(Contains(image, Encoding.UTF8.GetBytes("refshell-fixture-resource")));

        (byte[] shell, ShellStats s) = Shell.Strip(image);

        Assert.Equal(before, image); // input untouched
        Assert.Equal(image.Length, shell.Length);
        Assert.Empty(Shell.Problems(shell));
        Assert.True(s.Bodies > 10);
        Assert.Equal(1, s.Resources);
        Assert.True(s.FieldData >= 1);
        Assert.False(Contains(shell, Encoding.Unicode.GetBytes("refshell-secret-literal")));
        Assert.False(Contains(shell, Fixture.Table));
        Assert.False(Contains(shell, Encoding.UTF8.GetBytes("refshell-fixture-resource")));
        Assert.False(Contains(shell, Encoding.UTF8.GetBytes("RefShell.Tests.pdb"))); // CodeView path
    }

    [Fact]
    public void Keeps_metadata_names_signatures_and_constants()
    {
        byte[] image = Self();
        (byte[] shell, _) = Shell.Strip(image);

        using var a = new PEReader(ImmutableArray.Create(image));
        using var b = new PEReader(ImmutableArray.Create(shell));
        MetadataReader ma = a.GetMetadataReader(), mb = b.GetMetadataReader();
        Assert.Equal(Names(ma), Names(mb));

        // Constants live in metadata: kept, value for value.
        var answer = mb.FieldDefinitions.Select(mb.GetFieldDefinition).Single(f => mb.GetString(f.Name) == nameof(Fixture.Answer));
        Assert.Equal(Fixture.Answer, mb.GetBlobReader(mb.GetConstant(answer.GetDefaultValue()).Value).ReadInt32());
        var greeting = mb.FieldDefinitions.Select(mb.GetFieldDefinition).Single(f => mb.GetString(f.Name) == nameof(Fixture.Greeting));
        Assert.Equal(Fixture.Greeting, mb.GetBlobReader(mb.GetConstant(greeting.GetDefaultValue()).Value).ReadUTF16(Fixture.Greeting.Length * 2));

        // Signatures: same blob for every method.
        var sa = ma.MethodDefinitions.Select(h => ma.GetBlobBytes(ma.GetMethodDefinition(h).Signature)).ToList();
        var sb = mb.MethodDefinitions.Select(h => mb.GetBlobBytes(mb.GetMethodDefinition(h).Signature)).ToList();
        Assert.Equal(sa, sb);
    }

    static string[] Names(MetadataReader md) =>
        md.TypeDefinitions.Select(md.GetTypeDefinition)
            .SelectMany(t => new[] { md.GetString(t.Namespace) + "." + md.GetString(t.Name) }
                .Concat(t.GetMethods().Select(m => md.GetString(md.GetMethodDefinition(m).Name)))
                .Concat(t.GetFields().Select(f => md.GetString(md.GetFieldDefinition(f).Name))))
            .ToArray();

    [Fact]
    public void Shell_of_a_shell_is_the_same()
    {
        (byte[] once, _) = Shell.Strip(Self());
        (byte[] twice, ShellStats s) = Shell.Strip(once);
        Assert.Equal(once, twice);
        Assert.Equal(1, s.Resources); // the resource entry is still there, its bytes already zero
    }

    [Fact]
    public void Refuses_what_is_not_managed()
    {
        byte[] junk = Encoding.ASCII.GetBytes("MZ not really a PE file at all, just bytes");
        Assert.False(Shell.IsManaged(junk));
        Assert.ThrowsAny<Exception>(() => Shell.Strip(junk));
        Assert.True(Shell.IsManaged(Self()));
    }

    [Theory]
    [InlineData("sts2.dll", true)]
    [InlineData("GodotSharp.dll", true)]
    [InlineData("0Harmony.dll", true)]
    [InlineData("Steamworks.NET.dll", true)]
    [InlineData("System.Private.CoreLib.dll", false)]
    [InlineData("System.dll", false)]
    [InlineData("Microsoft.CSharp.dll", false)]
    [InlineData("mscorlib.dll", false)]
    [InlineData("netstandard.dll", false)]
    [InlineData("WindowsBase.dll", false)]
    [InlineData("sts2.pdb", false)]
    public void Keeps_game_assemblies_only(string file, bool kept) => Assert.Equal(kept, Shell.IsGameAssemblyName(file));
}
