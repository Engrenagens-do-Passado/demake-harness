namespace helengine.demake.unreal3;

internal static partial class Program
{
    static int RareCatalog(string iso, string output, string[] selection)
    {
        using var image = File.OpenRead(iso);
        var files = DiscIndex(image).Where(f => f.Name.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase) &&
            (selection.Length == 0 || selection.Contains(Path.GetFileName(f.Name), StringComparer.OrdinalIgnoreCase))).ToArray();
        if (files.Length == 0 || (selection.Length != 0 && files.Length != selection.Length))
            throw new InvalidDataException("Missing or ambiguous PKG selection.");
        var summary = new List<object>();
        var errors = new List<object>();
        int entries = 0;
        foreach (var f in files.OrderBy(f => f.Offset))
        {
            byte[] bytes = RareRead(image, f.Offset, checked((int)f.Size));
            int count;
            try { count = RareCount(bytes); }
            catch (InvalidDataException e) { errors.Add(new {f.Name, error = e.Message}); continue; }
            for (int i = 0; i < count; i++)
            {
                try
                {
                    var b = RareParse(bytes, f.Name, i);
                    summary.Add(new { b.Package, b.Index, b.BundleId, b.Sections, b.Names, parts = b.Parts.Length });
                    entries += b.Names.Length;
                }
                catch (Exception e) when (e is InvalidDataException or EndOfStreamException or OverflowException)
                { errors.Add(new { f.Name, index = i, error = e.Message }); }
            }
        }
        Save(output, new { packages = files.Length, bundles = summary, entries, errors });
        Console.WriteLine($"PKG={files.Length} CAFF={summary.Count} names={entries} rejected={errors.Count}");
        return errors.Count == 0 ? 0 : 2;
    }
}
