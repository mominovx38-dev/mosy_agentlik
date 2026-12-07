using System.IO.Compression;
using System.Xml.Linq;

namespace Mosy_proekt_2.Services;

internal static class SpreadsheetService
{
    private static readonly XNamespace MainNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelationshipNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static List<List<string>> ReadFirstSheet(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var sharedStrings = ReadSharedStrings(archive);
        var workbookEntry = archive.GetEntry("xl/workbook.xml")
            ?? throw new InvalidDataException("Bu fayl Excel .xlsx ish kitobi emas.");
        string? firstSheetRelationshipId;
        using (var workbookStream = workbookEntry.Open())
        {
            var workbook = XDocument.Load(workbookStream);
            firstSheetRelationshipId = (string?)workbook.Root?
                .Element(MainNamespace + "sheets")?
                .Elements(MainNamespace + "sheet")
                .FirstOrDefault()?
                .Attribute(RelationshipNamespace + "id");
        }

        var relationshipsEntry = archive.GetEntry("xl/_rels/workbook.xml.rels")
            ?? throw new InvalidDataException("Excel faylida varaq manzillari topilmadi.");
        string? worksheetTarget;
        using (var relationshipsStream = relationshipsEntry.Open())
        {
            var relationships = XDocument.Load(relationshipsStream);
            worksheetTarget = relationships.Root?.Elements()
                .FirstOrDefault(element => (string?)element.Attribute("Id") == firstSheetRelationshipId)?
                .Attribute("Target")?.Value;
        }

        if (string.IsNullOrWhiteSpace(worksheetTarget))
            throw new InvalidDataException("Excel faylida birinchi varaq topilmadi.");
        var sheetPath = worksheetTarget.StartsWith('/')
            ? worksheetTarget.TrimStart('/')
            : $"xl/{worksheetTarget}";
        var sheetEntry = archive.GetEntry(sheetPath)
            ?? throw new InvalidDataException("Excel faylida birinchi varaq topilmadi.");
        using var stream = sheetEntry.Open();
        var document = XDocument.Load(stream);
        var rows = new List<List<string>>();
        foreach (var row in document.Root?.Element(MainNamespace + "sheetData")?.Elements(MainNamespace + "row") ?? [])
        {
            var cells = new SortedDictionary<int, string>();
            foreach (var cell in row.Elements(MainNamespace + "c"))
            {
                var index = ColumnIndex((string?)cell.Attribute("r") ?? "A1");
                var type = (string?)cell.Attribute("t");
                var value = type == "inlineStr"
                    ? string.Concat(cell.Descendants(MainNamespace + "t").Select(text => text.Value))
                    : cell.Element(MainNamespace + "v")?.Value ?? string.Empty;
                if (type == "s" && int.TryParse(value, out var sharedIndex) && sharedIndex >= 0 && sharedIndex < sharedStrings.Count)
                    value = sharedStrings[sharedIndex];
                cells[index] = value;
            }

            var width = cells.Count == 0 ? 0 : cells.Keys.Max() + 1;
            var values = Enumerable.Repeat(string.Empty, width).ToList();
            foreach (var cell in cells)
                values[cell.Key] = cell.Value;
            rows.Add(values);
        }

        return rows;
    }

    public static async Task CreateCombinedReportAsync(IReadOnlyCollection<(string Employee, string Task, string Status, string Comment, string FilePath)> submissions, string destination)
    {
        var records = new List<(string Employee, string Task, string Status, string Comment, List<string> Values)>();
        var headers = new List<string>();
        foreach (var (employee, task, status, comment, path) in submissions)
        {
            if (!File.Exists(path))
                continue;

            var rows = ReadFirstSheet(path);
            if (rows.Count == 0)
                continue;

            if (headers.Count == 0)
                headers = rows[0];
            foreach (var row in rows.Skip(1).Where(row => row.Any(value => !string.IsNullOrWhiteSpace(value))))
                records.Add((employee, task, status, comment, row));
        }

        if (headers.Count == 0)
            headers = ["Hisobot ma'lumoti"];

        var outputRows = new List<IReadOnlyList<string>> { new[] { "Xodim", "Topshiriq", "Holat", "Admin izohi" }.Concat(headers).ToList() };
        outputRows.AddRange(records.Select(record => (IReadOnlyList<string>)new[] { record.Employee, record.Task, record.Status, record.Comment }.Concat(record.Values).ToList()));
        await WriteWorkbookAsync(destination, outputRows);
    }

    private static List<string> ReadSharedStrings(ZipArchive archive)
    {
        var entry = archive.GetEntry("xl/sharedStrings.xml");
        if (entry is null)
            return [];

        using var stream = entry.Open();
        var document = XDocument.Load(stream);
        return document.Root?.Elements(MainNamespace + "si")
            .Select(item => string.Concat(item.Descendants(MainNamespace + "t").Select(text => text.Value)))
            .ToList() ?? [];
    }

    private static async Task WriteWorkbookAsync(string path, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        await using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        WriteXml(archive, "[Content_Types].xml", new XDocument(
            new XElement("Types", new XAttribute("xmlns", "http://schemas.openxmlformats.org/package/2006/content-types"),
                new XElement("Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement("Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement("Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                new XElement("Override", new XAttribute("PartName", "/xl/worksheets/sheet1.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")))));
        WriteXml(archive, "_rels/.rels", new XDocument(
            new XElement("Relationships", new XAttribute("xmlns", "http://schemas.openxmlformats.org/package/2006/relationships"),
                new XElement("Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"), new XAttribute("Target", "xl/workbook.xml")))));
        WriteXml(archive, "xl/workbook.xml", new XDocument(
            new XElement(MainNamespace + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", RelationshipNamespace),
                new XElement(MainNamespace + "sheets",
                    new XElement(MainNamespace + "sheet", new XAttribute("name", "Umumiy hisobot"), new XAttribute("sheetId", "1"), new XAttribute(RelationshipNamespace + "id", "rId1"))))));
        WriteXml(archive, "xl/_rels/workbook.xml.rels", new XDocument(
            new XElement("Relationships", new XAttribute("xmlns", "http://schemas.openxmlformats.org/package/2006/relationships"),
                new XElement("Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"), new XAttribute("Target", "worksheets/sheet1.xml")))));

        var sheetRows = rows.Select((row, rowIndex) => new XElement(MainNamespace + "row", new XAttribute("r", rowIndex + 1),
            row.Select((value, columnIndex) => new XElement(MainNamespace + "c",
                new XAttribute("r", ColumnName(columnIndex) + (rowIndex + 1)),
                new XAttribute("t", "inlineStr"),
                new XElement(MainNamespace + "is", new XElement(MainNamespace + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value))))));
        WriteXml(archive, "xl/worksheets/sheet1.xml", new XDocument(
            new XElement(MainNamespace + "worksheet", new XElement(MainNamespace + "sheetData", sheetRows))));
    }

    private static void WriteXml(ZipArchive archive, string entryName, XDocument document)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        document.Save(stream);
    }

    private static int ColumnIndex(string cellReference)
    {
        var index = 0;
        foreach (var character in cellReference.TakeWhile(char.IsLetter))
            index = index * 26 + char.ToUpperInvariant(character) - 'A' + 1;
        return Math.Max(0, index - 1);
    }

    private static string ColumnName(int zeroBasedIndex)
    {
        var name = string.Empty;
        for (var index = zeroBasedIndex + 1; index > 0; index = (index - 1) / 26)
            name = (char)('A' + (index - 1) % 26) + name;
        return name;
    }
}
