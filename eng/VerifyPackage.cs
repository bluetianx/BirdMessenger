#:property PublishAot=false
// Run with .NET 10: dotnet run --file eng/VerifyPackage.cs -- <folder> <version> <commit>
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

var package = Path.Combine(args[0], $"BirdMessenger.{args[1]}");
using var main = ZipFile.OpenRead(package + ".nupkg");
using var symbols = ZipFile.OpenRead(package + ".snupkg");
using var manifest = Read(main, "BirdMessenger.nuspec");
var metadata = XDocument.Load(manifest).Root!.Elements().Single();
var ns = metadata.Name.Namespace;
if ((string?)metadata.Element(ns + "id") != "BirdMessenger" ||
    (string?)metadata.Element(ns + "version") != args[1] ||
    (string?)metadata.Element(ns + "repository")?.Attribute("commit") != args[2])
    throw new InvalidDataException("Unexpected package ID, version or source commit.");

if (main.Entries.Any(e => e.Name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) ||
                          e.Name.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)))
    throw new InvalidDataException("Keep debug symbols and MSBuild targets out of the main package.");

var frameworks = XDocument.Load("src/BirdMessenger/BirdMessenger.csproj")
    .Descendants("TargetFrameworks").Single().Value.Split(';');
foreach (var tfm in frameworks)
{
    var name = $"lib/{tfm}/BirdMessenger";
    using var dll = Read(main, name + ".dll");
    using var pdb = Read(symbols, name + ".pdb");
    using var xml = Read(main, name + ".xml");
    var api = XDocument.Load(xml).Root!;
    var members = api.Element("members")!.Elements("member").ToArray();
    if ((string?)api.Element("assembly")?.Element("name") != "BirdMessenger" ||
        !members.Any(m => ((string?)m.Attribute("name"))?.StartsWith(
            "M:BirdMessenger.HttpClientExtension.TusDownloadAsync(", StringComparison.Ordinal) == true) ||
        members.Any(m => string.IsNullOrWhiteSpace((string?)m.Element("summary"))))
        throw new InvalidDataException($"Missing or incomplete IntelliSense documentation for {tfm}.");

    using var pe = new PEReader(dll);
    if (!pe.TryOpenAssociatedPortablePdb(name + ".dll", _ => pdb, out var provider, out _) || provider is null)
        throw new InvalidDataException($"The PDB does not match {tfm}.");
    using (provider)
    {
        var reader = provider.GetMetadataReader();
        // Portable PDB custom debug information: Source Link and Embedded Source.
        var link = new Guid("CC110556-A091-4D38-9FEC-25AB9A351A6A");
        var embedded = new Guid("0E8A571B-6926-466E-B4AD-8AB04611F5FE");
        var mappings = reader.CustomDebugInformation.Select(reader.GetCustomDebugInformation)
            .Single(info => reader.GetGuid(info.Kind) == link);
        using var json = JsonDocument.Parse(reader.GetBlobBytes(mappings.Value));
        var url = json.RootElement.GetProperty("documents").GetProperty("/_/*").GetString();
        if (url != $"https://raw.githubusercontent.com/bluetianx/BirdMessenger/{args[2]}/*")
            throw new InvalidDataException($"Unexpected Source Link target for {tfm}: {url}");

        var count = 0;
        foreach (var handle in reader.Documents)
        {
            var doc = reader.GetDocument(handle);
            var path = reader.GetString(doc.Name);
            if (!path.StartsWith("/_/src/BirdMessenger/", StringComparison.Ordinal)) continue;
            var source = reader.GetCustomDebugInformation(handle).Select(reader.GetCustomDebugInformation)
                .Single(info => reader.GetGuid(info.Kind) == embedded);
            using var data = new MemoryStream(reader.GetBlobBytes(source.Value));
            var length = new BinaryReader(data).ReadInt32();
            using Stream content = length == 0 ? data : new DeflateStream(data, CompressionMode.Decompress);
            var hash = SHA256.HashData(content);
            if (!hash.SequenceEqual(reader.GetBlobBytes(doc.Hash)) ||
                !hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path[3..]))))
                throw new InvalidDataException($"Source checksum mismatch: {path}");
            count++;
        }
        if (count == 0) throw new InvalidDataException($"No source documents for {tfm}.");
        Console.WriteLine($"{tfm}: {members.Length} documented APIs, matching DLL, symbol package, Source Link and {count} embedded source files.");
    }
}

static MemoryStream Read(ZipArchive package, string name)
{
    using var input = (package.GetEntry(name) ?? throw new InvalidDataException($"Missing {name}")).Open();
    var output = new MemoryStream();
    input.CopyTo(output);
    output.Position = 0;
    return output;
}
