using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using ECommerceAnalytics.Application.Retail;

namespace ECommerceAnalytics.RetailImport;

internal static class XlsxSource
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly string[] Headers = ["InvoiceNo","StockCode","Description","Quantity","InvoiceDate","UnitPrice","CustomerID","Country"];

    public static IEnumerable<RetailSourceLine> Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var stringsStream = zip.GetEntry("xl/sharedStrings.xml")!.Open();
        using var stringReader = XmlReader.Create(stringsStream, Settings());
        var strings = XDocument.Load(stringReader).Root!.Elements(Ns+"si")
            .Select(e => string.Concat(e.Descendants(Ns+"t").Select(t => t.Value))).ToArray();
        using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        using var reader = XmlReader.Create(sheetStream, Settings());
        while (reader.ReadToFollowing("row", Ns.NamespaceName))
        {
            using var subtree = reader.ReadSubtree();
            var row = XElement.Load(subtree);
            var values = new string?[8];
            foreach (var cell in row.Elements(Ns+"c"))
            {
                var reference = (string?)cell.Attribute("r") ?? "";
                if (reference.Length == 0 || reference[0] is < 'A' or > 'H') throw new InvalidDataException("Unexpected source column.");
                var raw = cell.Element(Ns+"v")?.Value;
                values[reference[0]-'A'] = (string?)cell.Attribute("t") switch
                {
                    "s" => strings[int.Parse(raw!, CultureInfo.InvariantCulture)],
                    "inlineStr" => string.Concat(cell.Descendants(Ns+"t").Select(t=>t.Value)),
                    _ => raw
                };
            }
            var number = int.Parse((string)row.Attribute("r")!, CultureInfo.InvariantCulture);
            if (number == 1)
            {
                if (!values.SequenceEqual(Headers)) throw new InvalidDataException("Unexpected UCI headers.");
                continue;
            }
            yield return new RetailSourceLine(number, values[0]!, values[1]!, values[2],
                int.Parse(values[3]!, CultureInfo.InvariantCulture),
                DateTime.SpecifyKind(DateTime.FromOADate(double.Parse(values[4]!,CultureInfo.InvariantCulture)),DateTimeKind.Unspecified),
                decimal.Round(decimal.Parse(values[5]!,NumberStyles.Float,CultureInfo.InvariantCulture),4,MidpointRounding.AwayFromZero), values[6], values[7]!);
        }
    }

    private static XmlReaderSettings Settings() => new() { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null };
}
