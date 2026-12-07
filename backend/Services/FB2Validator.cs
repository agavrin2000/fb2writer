using System.Xml.Schema;
using System.Xml.Linq;
using System.Xml;

namespace FB2Writer.Services;

internal static class FB2Validator
{
    private static readonly Lazy<XmlSchemaSet> _schemas = new(() =>
    {
        var set = new XmlSchemaSet();
        var asm = typeof(FB2Validator).Assembly;
        var prefix = "FB2Writer.Schemas.";

        void Add(string? ns, string file)
        {
            using var stream = asm.GetManifestResourceStream(prefix + file)
                ?? throw new FileNotFoundException($"Ресурс {file} не найден.");
            using var reader = XmlReader.Create(stream);
            set.Add(ns, reader);
        }

        Add(null, "xlink.xsd");
        Add("http://www.w3.org/XML/1998/namespace", "FictionBookLang.xsd");
        Add("http://www.gribuser.ru/xml/fictionbook/2.0/genres", "FictionBookGenres.xsd");
        Add(null, "FictionBook.xsd");
        set.Compile();
        return set;
    });

    /// <summary>
    /// Валидирует XML-документ по XSD-схеме FB2 2.0.
    /// </summary>
    public static void Validate(XDocument doc)
    {
        var errors = new List<string>();
        doc.Validate(_schemas.Value, (o, e) =>
        {
            if (e.Severity == XmlSeverityType.Error)
                errors.Add($"Строка {e.Exception.LineNumber}: {e.Message}");
        });

        if (errors.Count > 0)
        {
            var summary = string.Join('\n', errors.Take(10));
            if (errors.Count > 10) summary += "\n... и другие ошибки.";
            throw new InvalidOperationException($"FB2 не валиден:\n{summary}");
        }
    }
}