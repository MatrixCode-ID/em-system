// Ported page import between documents from PdfCraft (crates/organize/src/import.rs,
// crates/organize/src/import/copy.rs @ 4cf59f81c27132d1a270ca107d26c726b0323459), MIT OR Apache-2.0.
// Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// Subset: deep copy of page graphs with shared objects copied once, resources merged from page-tree ancestors,
// annotation /P and GoTo destinations rewired, and named destinations made explicit. Form widgets, AcroForm field
// registration, outline carry, optional content registration and structure links are deliberately not ported:
// widgets and structure links are dropped. A reference to a source page that is not copied becomes null instead
// of dragging that page (and its tree) along.
namespace Em.Documents.Pdf;

internal sealed class PdfPageCopier
{
    private static readonly HashSet<string> SkipOnPage = ["Parent", "B", "StructParents", "Thumb", "PieceInfo"];
    private static readonly HashSet<string> SkipOnAnnotation = ["StructParent", "P"];

    private readonly PdfDocument _source;
    private readonly PdfDocument _destination;
    private readonly int _maxDepth;
    private readonly HashSet<int> _sourcePages;
    private int _depth;

    private PdfPageCopier(PdfDocument source, PdfDocument destination, HashSet<int> sourcePages,
        Dictionary<int, int> map, Dictionary<int, int> pages)
    {
        _source = source;
        _destination = destination;
        _sourcePages = sourcePages;
        _maxDepth = Math.Max(source.Options.MaxNestingDepth, 16);
        Map = map;
        Pages = pages;
    }

    /// <summary>Source object → destination object.</summary>
    private Dictionary<int, int> Map { get; }

    /// <summary>Source page → destination page, for destinations.</summary>
    private Dictionary<int, int> Pages { get; }

    /// <summary>Destination annotations to fix up once every page is copied.</summary>
    private List<int> Annotations { get; } = [];

    /// <summary>Copies <paramref name="sourcePages"/> of <paramref name="source"/> into <paramref name="destination"/> at
    /// <paramref name="at"/>, returning the new page object numbers in order.</summary>
    public static List<int> Import(PdfDocument destination, PdfDocument source, IReadOnlyList<int> sourcePages, int at)
    {
        var sourceTree = PdfPageTree.Walk(source);
        PdfPageTree.Check(sourcePages.ToList(), sourceTree.Count);
        var existing = PdfPageTree.Walk(destination);
        int root = PdfPageTree.Root(destination);
        var allSourcePages = sourceTree.Select(p => p.Number).ToHashSet();
        var copier = new PdfPageCopier(source, destination, allSourcePages, [], []);

        // Every destination page is allocated first, so destinations between copied pages resolve.
        var targets = new List<(int Page, int New, PdfDictionary Inherited)>();
        foreach (int i in sourcePages)
        {
            var (page, inherited) = sourceTree[i];
            int created = destination.Add(PdfNull.Instance);
            copier.Pages.TryAdd(page, created);
            targets.Add((page, created, inherited));
        }

        var annotationPages = new Dictionary<int, int>();
        var done = new HashSet<int>();
        var newPages = new List<int>();
        foreach (var (page, created, inherited) in targets)
        {
            // A page listed twice gets its own annotations (an annotation belongs to one page), sharing resources.
            var annotationCopier = done.Contains(page)
                ? new PdfPageCopier(source, destination, allSourcePages, [], copier.Pages)
                : copier;
            var sourceDictionary = source.Get(page) as PdfDictionary ?? new PdfDictionary();
            var resources = ResourcesWithAncestors(source, sourceDictionary);
            var d = new PdfDictionary();
            foreach (var (key, value) in sourceDictionary.Entries)
            {
                if (SkipOnPage.Contains(key) || (key == "Resources" && resources is not null))
                    continue;
                if (key == "Annots")
                {
                    var copied = new List<PdfObject>();
                    var list = source.Resolve(value) as PdfArray;
                    foreach (var annotation in list?.Items ?? [])
                    {
                        if (source.Resolve(annotation) is not PdfDictionary a || a.Name("Subtype") == "Widget")
                            continue;
                        int r;
                        if (annotation is PdfReference reference)
                            r = annotationCopier.CopyReference(reference.Number);
                        else
                        {
                            r = destination.Add(PdfNull.Instance);
                            destination.Set(r, annotationCopier.CopyValue(annotation, r));
                        }
                        annotationPages[r] = created;
                        copied.Add(new PdfReference(r));
                    }
                    if (copied.Count > 0)
                        d["Annots"] = new PdfArray(copied);
                    continue;
                }
                d[key] = copier.CopyValue(value, null);
            }
            if (resources is not null)
                d["Resources"] = copier.CopyValue(resources, null);
            foreach (string key in PdfPageTree.Inheritable)
                if (!d.Contains(key) && inherited[key] is { } value)
                    d[key] = copier.CopyValue(value, null);
            d["Type"] = new PdfName("Page");
            d["Parent"] = new PdfReference(root);
            destination.Set(created, d);
            if (!ReferenceEquals(annotationCopier, copier))
                copier.Annotations.AddRange(annotationCopier.Annotations);
            done.Add(page);
            newPages.Add(created);
        }
        copier.FixAnnotations(annotationPages);

        existing.InsertRange(Math.Clamp(at, 0, existing.Count), newPages.Select(n => new PdfPageEntry(n, new PdfDictionary())));
        PdfPageTree.Rebuild(destination, existing);
        return newPages;
    }

    private int CopyReference(int number)
    {
        if (Map.TryGetValue(number, out int known))
            return known;
        int created = _destination.Add(PdfNull.Instance);
        // Reserved first, so cycles end.
        Map[number] = created;
        _destination.Set(created, CopyValue(_source.Get(number), created));
        return created;
    }

    private PdfObject CopyValue(PdfObject value, int? self)
    {
        if (value is not (PdfReference or PdfArray or PdfDictionary or PdfStream))
            return value;
        if (value is PdfReference page && _sourcePages.Contains(page.Number))
            return Pages.TryGetValue(page.Number, out int target) ? new PdfReference(target) : PdfNull.Instance;
        if (_depth >= _maxDepth)
            throw new PdfLimitExceededException($"The pages refer to objects nested more than {_maxDepth} levels deep.");
        _depth++;
        try
        {
            return value switch
            {
                PdfReference r => _source.Get(r.Number) is PdfNull ? PdfNull.Instance : new PdfReference(CopyReference(r.Number)),
                PdfArray a => new PdfArray([.. a.Items.Select(x => CopyValue(x, null))]),
                PdfDictionary d => CopyDictionary(d, self),
                PdfStream s => new PdfStream(CopyDictionary(s.Dictionary, null), s.Data),
                _ => value
            };
        }
        finally
        {
            _depth--;
        }
    }

    private static bool IsAnnotation(PdfDictionary d) =>
        d.Name("Type") == "Annot" || (d.Contains("Subtype") && d.Contains("Rect") && !d.Contains("Type"));

    private PdfDictionary CopyDictionary(PdfDictionary d, int? self)
    {
        bool annotation = IsAnnotation(d);
        var output = new PdfDictionary();
        foreach (var (key, value) in d.Entries)
        {
            if (annotation && SkipOnAnnotation.Contains(key))
                continue;
            // Destinations of a registered annotation are rewritten afterwards, from the source.
            if (annotation && self is not null && key is "Dest" or "A")
            {
                output[key] = value;
                continue;
            }
            output[key] = CopyValue(value, null);
        }
        if (annotation && self is int number)
            Annotations.Add(number);
        return output;
    }

    /// <summary>A source destination mapped into the destination document, or null when its page was not copied.</summary>
    private PdfObject? MapDestination(PdfObject destination, int depth = 0)
    {
        if (depth > 4)
            return null;
        switch (destination)
        {
            case PdfName name:
                return NamedDestination(System.Text.Encoding.Latin1.GetBytes(name.Value)) is { } named ? MapDestination(named, depth + 1) : null;
            case PdfString text:
                return NamedDestination(text.Bytes) is { } found ? MapDestination(found, depth + 1) : null;
            case PdfReference:
                return MapDestination(_source.Resolve(destination), depth + 1);
            case PdfDictionary d:
                return d["D"] is { } inner ? MapDestination(inner, depth + 1) : null;
            case PdfArray { Items.Count: > 0 } array when array.Items[0] is PdfReference page && Pages.TryGetValue(page.Number, out int target):
                var items = new List<PdfObject>(array.Items.Count) { new PdfReference(target) };
                items.AddRange(array.Items.Skip(1).Select(x => CopyValue(x, null)));
                return new PdfArray(items);
            default:
                return null;
        }
    }

    private void FixAnnotations(Dictionary<int, int> annotationPages)
    {
        foreach (int annotation in Annotations.ToList())
        {
            if (_destination.Get(annotation) is not PdfDictionary current)
                continue;
            var d = current.Clone();
            if (annotationPages.TryGetValue(annotation, out int page))
                d["P"] = new PdfReference(page);
            if (d["Dest"] is { } dest)
                d["Dest"] = MapDestination(_source.Resolve(dest));
            if (d["A"] is { } actionValue)
            {
                if (_source.Resolve(actionValue) is PdfDictionary action)
                {
                    if (action.Name("S") == "GoTo")
                        d["A"] = action["D"] is { } target && MapDestination(_source.Resolve(target)) is { } mapped
                            ? new PdfDictionary { ["S"] = new PdfName("GoTo"), ["D"] = mapped }
                            : null;
                    else
                        // Other actions (URI, Launch, JavaScript) carry no page references of their own.
                        d["A"] = CopyValue(action, null);
                }
                else
                    d["A"] = null;
            }
            _destination.Set(annotation, d);
        }
    }

    /// <summary>A named destination from the catalog's /Dests dictionary or its /Names /Dests tree.</summary>
    private PdfObject? NamedDestination(byte[] name)
    {
        if (_source.Resolve(_source.Trailer["Root"] ?? PdfNull.Instance) is not PdfDictionary catalog)
            return null;
        string key = System.Text.Encoding.Latin1.GetString(name);
        if (catalog["Dests"] is { } dests && _source.Resolve(dests) is PdfDictionary table && table[key] is { } value)
            return _source.Resolve(value);
        if (catalog["Names"] is { } names && _source.Resolve(names) is PdfDictionary n && n["Dests"] is { } tree)
            return NameTreeLookup(tree, name, 0, []);
        return null;
    }

    private PdfObject? NameTreeLookup(PdfObject node, byte[] key, int depth, HashSet<int> seen)
    {
        if (depth > 32 || (node is PdfReference r && !seen.Add(r.Number)))
            return null;
        if (_source.Resolve(node) is not PdfDictionary d)
            return null;
        if (d["Names"] is { } names && _source.Resolve(names) is PdfArray pairs)
            for (int i = 0; i + 1 < pairs.Items.Count; i += 2)
                if (_source.Resolve(pairs.Items[i]) is PdfString s && s.Bytes.AsSpan().SequenceEqual(key))
                    return _source.Resolve(pairs.Items[i + 1]);
        if (d["Kids"] is { } kids && _source.Resolve(kids) is PdfArray list)
            foreach (var kid in list.Items)
                if (NameTreeLookup(kid, key, depth + 1, seen) is { } found)
                    return found;
        return null;
    }

    /// <summary>A page's /Resources completed with the names only its page-tree ancestors list, or null when
    /// the ancestors add nothing to what the page would have anyway.</summary>
    private static PdfObject? ResourcesWithAncestors(PdfDocument source, PdfDictionary page)
    {
        PdfDictionary? merged = page["Resources"] is { } own ? (source.Resolve(own) as PdfDictionary ?? new PdfDictionary()).Clone() : null;
        bool added = false;
        var seen = new HashSet<int>();
        var parent = page.Reference("Parent");
        while (parent is not null && seen.Add(parent.Number) && seen.Count <= 256)
        {
            if (source.Get(parent.Number) is not PdfDictionary node)
                break;
            parent = node.Reference("Parent");
            if (node["Resources"] is not { } theirsValue || source.Resolve(theirsValue) is not PdfDictionary theirs)
                continue;
            if (merged is null)
            {
                merged = theirs.Clone();
                continue;
            }
            foreach (var (category, entries) in theirs.Entries)
            {
                if (merged[category] is not { } mine)
                {
                    merged[category] = entries;
                    added = true;
                }
                else if (source.Resolve(mine) is PdfDictionary names && source.Resolve(entries) is PdfDictionary extra)
                {
                    var copy = names.Clone();
                    foreach (var (name, value) in extra.Entries)
                        if (!copy.Contains(name))
                            copy[name] = value;
                    if (copy.Count > names.Count)
                    {
                        merged[category] = copy;
                        added = true;
                    }
                }
            }
        }
        return added ? merged : null;
    }
}
