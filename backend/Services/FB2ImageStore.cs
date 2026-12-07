using System.Xml.Linq;

namespace FB2Writer.Services;

internal sealed class FB2ImageStore
{
    // Ключ — ID (без #), значение — Base64 + MIME.
    // OrdinalIgnoreCase — регистр ID в XML важен, но в fb2 часто #Cover.jpg vs #cover.jpg.
    private readonly Dictionary<string, (string Base64, string ContentType)> _byId =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Заполняет кэш из документа FB2. Вызывается один раз на открытие файла.</summary>
    public void LoadFrom(XDocument doc)
    {
        _byId.Clear();
        foreach (var bin in doc.Descendants(FB2Constants.Ns + "binary"))
        {
            var id = bin.Attribute("id")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(id)) continue;

            var mime = bin.Attribute("content-type")?.Value ?? "image/jpeg";
            var base64 = new string([.. bin.Value.Where(c => !char.IsWhiteSpace(c))]);
            _byId.TryAdd(id, (base64, mime));
        }
    }

    /// <summary>Возвращает строку data URL по href (вида "#cover.jpg") или пустую строку.</summary>
    public string Resolve(string? href)
    {
        if (string.IsNullOrWhiteSpace(href)) return string.Empty;
        if (!_byId.TryGetValue(href.Trim().TrimStart('#'), out var d)) return string.Empty;
        return $"data:{d.ContentType};base64,{d.Base64}";
    }

    /// <summary>Сохраняет изображение в кэш. Возвращает ID для xlink:href.</summary>
    public string Store(string base64, string contentType, string? forcedId = null, string? fallbackId = null)
    {
        var id = (forcedId ?? fallbackId ?? "").Trim();
        if (string.IsNullOrEmpty(id))
            id = Guid.NewGuid().ToString("N");
        _byId[id] = (base64, contentType);
        return id;
    }

    /// <summary>
    /// Создаёт отсортированные элементы &lt;binary&gt; по содержимому кэша.
    /// Порядок детерминирован (Ordinal), чтобы повторное сохранение книги не меняло файл.
    /// </summary>
    public IEnumerable<XElement> CreateBinaryElements()
    {
        foreach (var item in _byId.OrderBy(kvp => kvp.Key, StringComparer.Ordinal))
        {
            yield return new XElement(FB2Constants.Ns + "binary",
                new XAttribute("id", item.Key),
                new XAttribute("content-type", item.Value.ContentType),
                item.Value.Base64);
        }
    }
}