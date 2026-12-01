// Ported page-tree walk, flat rebuild and page operations from PdfCraft (crates/organize/src/lib.rs
// @ 4cf59f81c27132d1a270ca107d26c726b0323459), MIT OR Apache-2.0.
// Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// Subset: pages, rotation, rebuild, rotate_pages, delete_pages, move_pages and insert_blank_page. Deleting pages
// does not prune bookmarks, links, form widgets or page labels; the saver writes references to deleted pages as
// null instead, so their content does not stay in the file.
namespace Em.Documents.Pdf;

internal readonly record struct PdfPageEntry(int Number, PdfDictionary Inherited);

internal static class PdfPageTree
{
    public static readonly string[] Inheritable = ["Resources", "MediaBox", "CropBox", "Rotate"];
    private const int MaxNodes = 1_000_000;

    public static int Root(PdfDocument document) =>
        document.Resolve(document.Trailer["Root"] ?? PdfNull.Instance) is PdfDictionary catalog && catalog.Reference("Pages") is { } pages
            ? pages.Number
            : throw new PdfFormatException("The document has no page tree.");

    /// <summary>The leaf pages in order, with the inheritable attributes of their nearest ancestors.</summary>
    public static List<PdfPageEntry> Walk(PdfDocument document)
    {
        int root = Root(document);
        var pages = new List<PdfPageEntry>();
        var seen = new HashSet<int>();
        var pending = new Stack<(List<PdfObject> Kids, int Next, PdfObject?[] Owners)>();
        pending.Push(([new PdfReference(root)], 0, new PdfObject?[Inheritable.Length]));
        while (pending.Count > 0)
        {
            var (kids, next, inherited) = pending.Pop();
            if (next >= kids.Count)
                continue;
            pending.Push((kids, next + 1, inherited));
            if (kids[next] is not PdfReference node)
                continue;
            if (seen.Count >= MaxNodes)
                break;
            if (!seen.Add(node.Number) || document.Get(node.Number) is not PdfDictionary d)
                continue;
            var owners = (PdfObject?[])inherited.Clone();
            for (int i = 0; i < Inheritable.Length; i++)
                if (d[Inheritable[i]] is { } value)
                    owners[i] = value;
            bool isPages = d.Name("Type") == "Pages" || (d.Contains("Kids") && d.Name("Type") != "Page");
            if (isPages)
            {
                if (d["Kids"] is { } list && document.Resolve(list) is PdfArray array)
                    pending.Push((array.Items, 0, owners));
                continue;
            }
            var attributes = new PdfDictionary();
            for (int i = 0; i < Inheritable.Length; i++)
                if (owners[i] is { } value)
                    attributes[Inheritable[i]] = value;
            pages.Add(new PdfPageEntry(node.Number, attributes));
        }
        return pages;
    }

    /// <summary>Rebuilds the tree as one flat node holding <paramref name="order"/>, attributes pushed down.</summary>
    public static void Rebuild(PdfDocument document, IReadOnlyList<PdfPageEntry> order)
    {
        int root = Root(document);
        foreach (var (page, inherited) in order)
        {
            var d = (document.Get(page) as PdfDictionary ?? new PdfDictionary()).Clone();
            foreach (string key in Inheritable)
                if (!d.Contains(key) && inherited[key] is { } value)
                    d[key] = value;
            d["Parent"] = new PdfReference(root);
            document.Set(page, d);
        }
        var node = (document.Get(root) as PdfDictionary ?? new PdfDictionary()).Clone();
        node["Type"] = new PdfName("Pages");
        node["Kids"] = new PdfArray([.. order.Select(p => (PdfObject)new PdfReference(p.Number))]);
        node["Count"] = new PdfInteger(order.Count);
        foreach (string key in Inheritable)
            node.Remove(key);
        node.Remove("Parent");
        document.Set(root, node);
    }

    public static int Rotation(PdfDocument document, PdfDictionary attributes)
    {
        long rotate = attributes["Rotate"] is { } value && document.Resolve(value) is PdfInteger n ? n.Value : 0;
        return (int)(((rotate % 360) + 360) % 360);
    }

    public static PdfRectangle? Rectangle(PdfDocument document, PdfObject? value)
    {
        if (value is null || document.Resolve(value) is not PdfArray { Items.Count: >= 4 } array)
            return null;
        double[] v = new double[4];
        for (int i = 0; i < 4; i++)
        {
            switch (document.Resolve(array.Items[i]))
            {
                case PdfInteger n: v[i] = n.Value; break;
                case PdfReal r: v[i] = r.Value; break;
                default: return null;
            }
        }
        return new PdfRectangle(Math.Min(v[0], v[2]), Math.Min(v[1], v[3]), Math.Max(v[0], v[2]), Math.Max(v[1], v[3]));
    }

    public static PdfPageInfo Info(PdfDocument document, int index, PdfPageEntry entry)
    {
        var page = document.Get(entry.Number) as PdfDictionary ?? new PdfDictionary();
        PdfObject? Attribute(string key) => page[key] ?? entry.Inherited[key];
        var media = Rectangle(document, Attribute("MediaBox")) ?? new PdfRectangle(0, 0, 612, 792);
        var crop = Rectangle(document, Attribute("CropBox")) ?? media;
        var attributes = new PdfDictionary();
        if (Attribute("Rotate") is { } rotate)
            attributes["Rotate"] = rotate;
        return new PdfPageInfo(index, media, crop, Rotation(document, attributes));
    }

    public static void Check(IReadOnlyCollection<int> indices, int count)
    {
        foreach (int i in indices)
            if (i < 0 || i >= count)
                throw new ArgumentOutOfRangeException(nameof(indices), i,
                    count == 0 ? "The document's page tree lists no pages." : $"Page index {i} does not exist; the document has {count} pages.");
    }

    public static void RotatePages(PdfDocument document, IReadOnlyCollection<int> indices, int degrees)
    {
        if (degrees % 90 != 0)
            throw new ArgumentException("Rotation must be a multiple of 90 degrees.", nameof(degrees));
        var all = Walk(document);
        Check(indices, all.Count);
        int delta = ((degrees % 360) + 360) % 360;
        foreach (int i in indices)
        {
            var (page, inherited) = all[i];
            // Repeated indices see the earlier edits instead of the walk's snapshot.
            var current = document.Get(page) as PdfDictionary ?? new PdfDictionary();
            int rotation = Rotation(document, current.Contains("Rotate") ? current : inherited);
            var d = current.Clone();
            d["Rotate"] = new PdfInteger((rotation + delta) % 360);
            document.Set(page, d);
        }
    }

    public static IReadOnlyList<int> DeletePages(PdfDocument document, IReadOnlyCollection<int> indices)
    {
        var all = Walk(document);
        Check(indices, all.Count);
        var removed = new HashSet<int>(indices);
        var keep = all.Where((_, i) => !removed.Contains(i)).ToList();
        if (keep.Count == 0)
            throw new InvalidOperationException("A document must keep at least one page.");
        Rebuild(document, keep);
        return [.. all.Where((_, i) => removed.Contains(i)).Select(p => p.Number)];
    }

    public static void MovePages(PdfDocument document, IReadOnlyCollection<int> indices, int to)
    {
        var all = Walk(document);
        Check(indices, all.Count);
        var sorted = indices.Distinct().Order().ToList();
        var moving = sorted.Select(i => all[i]).ToList();
        var rest = all.Where((_, i) => !sorted.Contains(i)).ToList();
        rest.InsertRange(Math.Clamp(to, 0, rest.Count), moving);
        Rebuild(document, rest);
    }

    public static void InsertBlankPage(PdfDocument document, int at, double width, double height)
    {
        if (!(width > 0) || !(height > 0) || double.IsInfinity(width) || double.IsInfinity(height))
            throw new ArgumentOutOfRangeException(nameof(width), "A page needs a positive, finite width and height.");
        var all = Walk(document);
        int root = Root(document);
        var page = new PdfDictionary
        {
            ["Type"] = new PdfName("Page"),
            ["Parent"] = new PdfReference(root),
            ["MediaBox"] = PdfArray.Of(new PdfInteger(0), new PdfInteger(0), new PdfReal(width), new PdfReal(height)),
            ["Resources"] = new PdfDictionary()
        };
        int number = document.Add(page);
        all.Insert(Math.Clamp(at, 0, all.Count), new PdfPageEntry(number, new PdfDictionary()));
        Rebuild(document, all);
    }
}
