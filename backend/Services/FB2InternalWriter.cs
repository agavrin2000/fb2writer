// backend/Services/Fb2/Fb2Writer.cs
using System.Xml.Linq;
using System.Text;
using System.Text.Json;
using FB2Writer.Models;
using System.Xml;
using System.Globalization;

namespace FB2Writer.Services;

internal sealed class FB2InternalWriter(FB2ImageStore images)
{
    /// <summary>
    /// Записывает FB2-документ в поток. Выполняет валидацию перед записью.
    /// </summary>
    public void Write(Stream output, JsonElement book)
    {
        book.TryGetProperty("content", out var content);
        book.TryGetProperty("metadata", out var metadata);
        book.TryGetProperty("footnotes", out var footnotes);

        images.LoadFrom(XDocument.Parse("...")); // Пустой, перед BuildDescription
        // 1. Создаем корневой элемент
        XElement rootElement = new(FB2Constants.Ns + "FictionBook",
            new XAttribute(XNamespace.Xmlns + "FB2Constants.Xlink", FB2Constants.Xlink.NamespaceName),
            new XAttribute(XNamespace.Xml + "lang", "ru"),
            BuildDescription(metadata), // Эти методы теперь должны принимать JsonElement
            BuildBody(content),
            BuildNotesBody(footnotes)
        );

        // 2. Добавляем бинарные данные из кэша
        rootElement.Add(images.CreateBinaryElements());

        // 3. Формируем финальный документ
        XDocument fb2Doc = new(
            new XDeclaration("1.0", "utf-8", null),
            rootElement
        );

        FB2Validator.Validate(fb2Doc);

        var settings = new XmlWriterSettings
        {
            Indent = true,
            Encoding = new System.Text.UTF8Encoding(false), // UTF-8 без BOM для лучшей совместимости
            CheckCharacters = false // Важно, если в тексте могут быть спецсимволы
        };
        using var writer = XmlWriter.Create(output, settings);
        fb2Doc.Save(writer);
    }
    /// <summary>
    /// Сохраняет JSON-представление документа обратно в FB2-формат (XML) и записывает в поток.
    /// Поддерживает экспорт в обычный FB2-файл или упаковку в ZIP-архив.
    /// </summary>
    /// <param name="outputStream">Выходной поток, в который будет записан результат.</param>
    /// <param name="fileName">Имя файла, определяющее формат выхода (FB2 или ZIP).</param>
    /// <param name="jsonContent">JSON-строка с данными редактора (метаданные, контент, сноски).</param>
    public void ConvertJsonToFb2(Stream outputStream, JsonElement jsonContent)
    {
        try
        {
            ProcessData(jsonContent, outputStream);
        }
        catch (JsonException ex)
        {
            throw new Exception($"Некорректный формат JSON: {ex.Message}", ex);
        }
        catch (Exception ex)
        {
            throw new Exception($"Ошибка конвертации: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Обрабатывает JSON-данные и формирует из них FB2-документ.
    /// </summary>
    /// <param name="data">Корневой элемент JSON-документа.</param>
    /// <param name="outputStream">Поток для записи результата.</param>
    /// <param name="fileName">Имя файла для определения формата сохранения.</param>
    private void ProcessData(JsonElement data, Stream outputStream)
    {
        // Извлекаем элементы (используем GetProperty или TryGetProperty)
        // Если элемента нет, передаем "пустой" JsonElement (ValueKind == Undefined)
        data.TryGetProperty("content", out JsonElement content);
        data.TryGetProperty("metadata", out JsonElement metadata);
        data.TryGetProperty("footnotes", out JsonElement footnotes);

        // 1. Создаем корневой элемент
        XElement rootElement = new(FB2Constants.Ns + "FictionBook",
            new XAttribute(XNamespace.Xmlns + "FB2Constants.Xlink", FB2Constants.Xlink.NamespaceName),
            new XAttribute(XNamespace.Xml + "lang", "ru"),
            BuildDescription(metadata), // Эти методы теперь должны принимать JsonElement
            BuildBody(content),
            BuildNotesBody(footnotes)
        );

        // 2. Добавляем бинарные данные из кэша
        rootElement.Add(images.CreateBinaryElements());

        // 3. Формируем финальный документ
        XDocument fb2Doc = new(
            new XDeclaration("1.0", "utf-8", null),
            rootElement
        );

        FB2Validator.Validate(fb2Doc);

        var settings = new XmlWriterSettings
        {
            Indent = true,
            Encoding = new System.Text.UTF8Encoding(false), // UTF-8 без BOM для лучшей совместимости
            CheckCharacters = false // Важно, если в тексте могут быть спецсимволы
        };
        using var writer = XmlWriter.Create(outputStream, settings);
        fb2Doc.Save(writer);
    }

  
    /// <summary>
    /// Создаёт XML-элемент &lt;description&gt;, содержащий основные метаданные книги в FB2-документе.
    /// Включает информацию о заглавии, документе, издательстве и пользовательские поля.
    /// </summary>
    /// <param name="meta">JSON-элемент, содержащий метаданные из frontend.</param>
    /// <returns>Элемент &lt;description&gt; со всеми вложенными тегами.</returns>
    private XElement BuildDescription(JsonElement meta)
    {
        var description = new XElement(FB2Constants.Ns + "description");

        // 1 & 2. Обработка TitleInfo и SrcTitleInfo
        // Если свойства нет, передаем пустой JsonElement (ValueKind.Undefined)
        meta.TryGetProperty("titleInfo", out var titleInfoNode);
        description.Add(BuildTitleInfo(FB2Constants.Ns + "title-info", titleInfoNode));

        meta.TryGetProperty("srcTitleInfo", out var srcTitleInfoNode);
        if (srcTitleInfoNode.ValueKind != JsonValueKind.Undefined)
            description.Add(BuildTitleInfo(FB2Constants.Ns + "src-title-info", srcTitleInfoNode));

        // 3. Document Info
        if (meta.TryGetProperty("documentInfo", out var docInfoNode))
        {
            var docInfo = new XElement(FB2Constants.Ns + "document-info");

            docInfoNode.TryGetProperty("authors", out var docAuthors);
            AddPersons(docInfo, FB2Constants.Ns + "author", docAuthors);

            docInfoNode.TryGetProperty("program", out var program);
            AddTo(docInfo, FB2Constants.Ns + "program-used", program);

            docInfoNode.TryGetProperty("date", out var date);
            docInfoNode.TryGetProperty("dateValue", out var dateVal);
            AddDate(docInfo, FB2Constants.Ns + "date", date, dateVal);

            docInfoNode.TryGetProperty("srcUrl", out var srcUrl);
            AddMultipleTo(docInfo, FB2Constants.Ns + "src-url", srcUrl);

            docInfoNode.TryGetProperty("srcOcr", out var srcOcr);
            AddTo(docInfo, FB2Constants.Ns + "src-ocr", srcOcr);

            docInfoNode.TryGetProperty("id", out var docId);
            AddTo(docInfo, FB2Constants.Ns + "id", docId);

            docInfoNode.TryGetProperty("version", out var version);
            AddTo(docInfo, FB2Constants.Ns + "version", version);

            docInfoNode.TryGetProperty("history", out var history);
            AddRichText(docInfo, FB2Constants.Ns + "history", history);

            if (docInfo.HasElements) description.Add(docInfo);
        }

        // 4. Publish Info
        if (meta.TryGetProperty("publishInfo", out var pubNode))
        {
            var pubInfo = new XElement(FB2Constants.Ns + "publish-info");

            pubNode.TryGetProperty("bookName", out var bName);
            AddTo(pubInfo, FB2Constants.Ns + "book-name", bName);

            pubNode.TryGetProperty("publisher", out var publr);
            AddTo(pubInfo, FB2Constants.Ns + "publisher", publr);

            pubNode.TryGetProperty("city", out var city);
            AddTo(pubInfo, FB2Constants.Ns + "city", city);

            pubNode.TryGetProperty("year", out var year);
            AddTo(pubInfo, FB2Constants.Ns + "year", year);

            pubNode.TryGetProperty("isbn", out var isbn);
            AddTo(pubInfo, FB2Constants.Ns + "isbn", isbn);

            pubNode.TryGetProperty("sequence", out var seq);
            AddSequences(pubInfo, FB2Constants.Ns + "sequence", seq);

            if (pubInfo.HasElements) description.Add(pubInfo);
        }

        // 5. Custom Info
        if (meta.TryGetProperty("customInfo", out var customArray) && customArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in customArray.EnumerateArray())
            {
                item.TryGetProperty("infoType", out var infoType);
                item.TryGetProperty("value", out var val);

                string? typeStr = infoType.GetString();
                if (!string.IsNullOrEmpty(typeStr))
                {
                    description.Add(new XElement(FB2Constants.Ns + "custom-info",
                        new XAttribute("info-type", typeStr),
                        val.GetString()));
                }
            }
        }

        return description;
    }

    /// <summary>
    /// Создаёт элемент &lt;title-info&gt; или &lt;src-title-info&gt; на основе переданных данных.
    /// Содержит жанры, авторов, название, аннотацию и другую информацию о произведении.
    /// </summary>
    /// <param name="name">Имя элемента: <c>title-info</c> или <c>src-title-info</c>.</param>
    /// <param name="node">JSON-узел с данными для заполнения.</param>
    /// <returns>Готовый элемент XML или <see langword="null"/>, если данные отсутствуют.</returns>
    private XElement? BuildTitleInfo(XName name, JsonElement node)
    {
        // Проверка, существует ли узел
        if (node.ValueKind == JsonValueKind.Undefined || node.ValueKind == JsonValueKind.Null) return null;

        var el = new XElement(name);

        node.TryGetProperty("genres", out var genres);
        AddMultipleTo(el, FB2Constants.Ns + "genre", genres);

        node.TryGetProperty("authors", out var authors);
        AddPersons(el, FB2Constants.Ns + "author", authors);

        // Обработка разных ключей (Title или BookTitle)
        if (node.TryGetProperty("title", out var title) || node.TryGetProperty("bookTitle", out title))
            AddTo(el, FB2Constants.Ns + "book-title", title);

        node.TryGetProperty("annotation", out var annotation);
        AddRichText(el, FB2Constants.Ns + "annotation", annotation);

        node.TryGetProperty("keywords", out var keywords);
        AddTo(el, FB2Constants.Ns + "keywords", keywords);

        node.TryGetProperty("date", out var date);
        node.TryGetProperty("dateValue", out var dateVal);
        AddDate(el, FB2Constants.Ns + "date", date, dateVal);

        // Обложка
        var coverId = (name == FB2Constants.Ns + "title-info") ? "cover.jpg" : "src-cover.jpg";
        if (node.TryGetProperty("coverPage", out var coverNode) && coverNode.ValueKind != JsonValueKind.Null)
        {
            JsonElement finalCoverNode = coverNode;

            // НОРМАЛИЗАЦИЯ: если пришла строка, создаем временный документ с нужной структурой
            if (coverNode.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(coverNode.GetString()))
            {
                var rawJson = $"{{\"attrs\": {{\"src\": \"{coverNode.GetString()}\" }} }}";
                finalCoverNode = JsonDocument.Parse(rawJson).RootElement;
                var img = CreateImage(finalCoverNode, coverId);
                if (img != null)
                {
                    el.Add(new XElement(FB2Constants.Ns + "coverpage", img));
                }
            }
        }

        node.TryGetProperty("lang", out var lang);
        AddTo(el, FB2Constants.Ns + "lang", lang);

        node.TryGetProperty("srcLang", out var srcLang);
        AddTo(el, FB2Constants.Ns + "src-lang", srcLang);

        node.TryGetProperty("translators", out var translators);
        AddPersons(el, FB2Constants.Ns + "translator", translators);

        node.TryGetProperty("sequence", out var sequence);
        AddSequences(el, FB2Constants.Ns + "sequence", sequence);

        return el.HasElements ? el : null;
    }

    /// <summary>
    /// Добавляет форматированный текст (например, аннотацию или историю) как дочерний элемент.
    /// Поддерживает сложную структуру с абзацами, стилями и вложениями.
    /// </summary>
    /// <param name="parent">Родительский XML-элемент, к которому добавляется содержимое.</param>
    /// <param name="name">Имя создаваемого элемента (например, <c>annotation</c>).</param>
    /// <param name="node">JSON-представление rich-текста.</param>
    private void AddRichText(XElement parent, XName name, JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Undefined || node.ValueKind == JsonValueKind.Null) return;

        // Для RichText (который может быть сложным объектом или массивом) 
        // логика пустой строки обычно проверяется внутри ConvertNode или по ValueKind
        if (node.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(node.GetString())) return;

        var converted = ConvertNode(node);

        if (converted is XElement tempEl)
        {
            bool hasContent = tempEl.HasElements || !string.IsNullOrWhiteSpace(tempEl.Value);

            if (hasContent)
            {
                // Проверяем, состоит ли элемент только из empty-line
                bool isEmptyLineOnly = tempEl.Elements().All(e => e.Name == "empty-line");

                if (isEmptyLineOnly) return; // Не добавляем, если только пустые строки

                var content = tempEl.Name == "temp" ? tempEl.Nodes() : (object)tempEl;
                parent.Add(new XElement(name, content));
            }
        }
    }

    /// <summary>
    /// Создаёт корневой элемент &lt;body&gt; документа на основе JSON-структуры контента.
    /// Используется для восстановления основного текста книги.
    /// </summary>
    /// <param name="content">JSON-элемент, представляющий структуру контента.</param>
    /// <returns>Элемент &lt;body&gt; с вложенной структурой разделов и параграфов.</returns>
    private XElement BuildBody(JsonElement content)
    {
        // В System.Text.Json проверяем наличие свойства и что это массив
        if (content.TryGetProperty("content", out var nodes) &&
            nodes.ValueKind == JsonValueKind.Array &&
            nodes.GetArrayLength() > 0)
        {
            // EnumerateArray().First() — аналог nodes[0]
            return (XElement?)ConvertNode(nodes[0]) ?? new XElement(FB2Constants.Ns + "body");
        }

        return new XElement(FB2Constants.Ns + "body");
    }

    /// <summary>
    /// Рекурсивно преобразует узел JSON в соответствующий XML-элемент FB2.
    /// Обрабатывает блоки, инлайны, стили, изображения и другие типы контента.
    /// </summary>
    /// <param name="node">Текущий JSON-узел для преобразования.</param>
    /// <returns>Соответствующий XML-элемент или массив элементов, либо <see langword="null"/>.</returns>
    private object? ConvertNode(JsonElement node)
    {
        // 1. Проверка на пустоту
        if (node.ValueKind == JsonValueKind.Undefined || node.ValueKind == JsonValueKind.Null)
            return null;

        // 2. Если пришел МАССИВ, обрабатываем элементы рекурсивно
        if (node.ValueKind == JsonValueKind.Array)
        {
            var items = new List<object>(node.GetArrayLength());
            foreach (var item in node.EnumerateArray())
            {
                var converted = ConvertNode(item);
                if (converted != null) ExtractContent(items, converted);
            }
            return items;
        }

        // 3. Извлекаем тип узла
        node.TryGetProperty("type", out var typeProp);
        string type = typeProp.GetString() ?? "";

        // 4. Собираем отфильтрованные дочерние узлы
        List<object> children = [];
        if (node.TryGetProperty("content", out var rawChildNodes) && rawChildNodes.ValueKind == JsonValueKind.Array)
        {
            children.Capacity = rawChildNodes.GetArrayLength();
            foreach (var childNode in rawChildNodes.EnumerateArray())
            {
                var converted = ConvertNode(childNode);
                if (converted != null) ExtractContent(children, converted);
            }
        }

        return type switch
        {
            "doc" => new XElement("temp", children),
            "paragraph" => CreateParagraph(node, [.. children]),
            "table" => CreateElementWithId("table", node, [.. children]),
            "tableRow" => new XElement(FB2Constants.Ns + "tr", children),
            "tableHeader" => CreateTableCell(node, "th", children),
            "tableCell" => CreateTableCell(node, "td", children),
            "text" => WrapTextWithMarks(node),
            "fb2Section" => CreateElementWithId("section", node, [.. children]),
            "fb2BodySection" => new XElement(FB2Constants.Ns + "body", children),
            "fb2Annotation" => CreateElementWithId("annotation", node, [.. children]),
            "fb2Title" => new XElement(FB2Constants.Ns + "title", children),
            "fb2Cite" => CreateElementWithId("cite", node, [.. children]),
            "fb2Epigraph" => CreateElementWithId("epigraph", node, [.. children]),
            "fb2TextAuthor" => CreateElementWithId("text-author", node, [.. children]),
            "fb2Poem" => CreateElementWithId("poem", node, [.. children]),
            "fb2Stanza" => new XElement(FB2Constants.Ns + "stanza", children),
            "fb2V" => CreateElementWithId("v", node, [.. children]),
            "fb2Subtitle" => CreateElementWithId("subtitle", node, [.. children]),
            "fb2Date" => CreateDate(node),
            "fb2BlockImage" => CreateImage(node),
            "fb2InlineImage" => CreateImage(node),
            _ => null
        };
    }

    /// <summary>
    /// Безопасно добавляет контент в указанный список, корректно обрабатывая строки, коллекции и отдельные объекты.
    /// Если контент является перечисляемой коллекцией (например, массивом или списком), его элементы добавляются по одному.
    /// В противном случае — объект добавляется целиком.
    /// </summary>
    /// <param name="list">Список, в который будет добавлен контент.</param>
    /// <param name="content">Контент для добавления: строка, коллекция или одиночный объект.</param>
    private static void ExtractContent(List<object> list, object content)
    {
        // Если это строка — добавляем как есть (текстовый узел)
        if (content is string)
        {
            list.Add(content);
        }
        // Если это коллекция (массив/список от рекурсии) — разворачиваем
        else if (content is System.Collections.IEnumerable collection)
        {
            foreach (var item in collection)
            {
                if (item != null) list.Add(item);
            }
        }
        // В остальных случаях (XElement, XText и т.д.) — просто добавляем
        else
        {
            list.Add(content);
        }
    }

    /// <summary>
    /// Создаёт XML-элемент абзаца &lt;p&gt; с дочерними элементами или пустую строку &lt;empty-line&gt;, если контент отсутствует.
    /// Также устанавливает атрибуты id и style из JSON-узла, если они присутствуют.
    /// </summary>
    /// <param name="node">Исходный JSON-узел, содержащий данные, включая атрибуты.</param>
    /// <param name="children">Коллекция дочерних элементов (текст, теги), которые будут вложены в абзац.</param>
    /// <returns>Элемент &lt;p&gt; с содержимым или &lt;empty-line&gt; при отсутствии контента.</returns>
    private static XElement CreateParagraph(JsonElement node, IEnumerable<object> children)
    {
        var p = children.GetEnumerator().MoveNext()
            ? new XElement(FB2Constants.Ns + "p", children)
            : new XElement(FB2Constants.Ns + "empty-line");

        if (p.Name == FB2Constants.Ns + "p" && node.TryGetProperty("attrs", out var attrs))
        {
            SetAttr(p, "id", attrs);
            SetAttr(p, "style", attrs);
        }

        return p;
    }

    /// <summary>
    /// Создаёт XML-элемент ячейки таблицы &lt;th, td&gt; с дочерними элементами.
    /// Также устанавливает атрибуты id, style, colspan  и т.п. из JSON-узла, если они присутствуют.
    /// </summary>
    /// <param name="node">Исходный JSON-узел, содержащий данные, включая атрибуты.</param>
    /// <param name="type">Тип ячейки: th или td.</param>
    /// <param name="children">Коллекция дочерних элементов (текст, теги), которые будут вложены в абзац.</param>
    /// <returns>Элемент &lt;th, td&gt; с содержимым.</returns>
    private static XElement CreateTableCell(JsonElement node, string type, IEnumerable<object> children)
    {
        var cell = new XElement(FB2Constants.Ns + type, children);

        if (node.TryGetProperty("attrs", out var attrs))
        {
            SetAttr(cell, "id", attrs);
            SetAttr(cell, "colspan", attrs);
            SetAttr(cell, "rowspan", attrs);
            SetAttr(cell, "align", attrs);
            SetAttr(cell, "valign", attrs);
            SetAttr(cell, "style", attrs);
        }

        return cell;
    }

    /// <summary>
    /// Создаёт XML-элемент с заданным именем и присваивает ему атрибут ID на основе данных из JSON.
    /// Для элемента типа "section" атрибут ID извлекается под ключом "elementId" и сохраняется как "id".
    /// Для других элементов используется стандартный ключ "id".
    /// </summary>
    /// <param name="nodeName">Имя создаваемого XML-элемента (например, "section", "title").</param>
    /// <param name="node">JSON-узел, содержащий атрибуты в поле "attrs".</param>
    /// <param name="children">Дочерние элементы, которые будут вложены в созданный элемент.</param>
    /// <returns>Новый XML-элемент с заданным именем, содержимым и атрибутом ID (если указан).</returns>
    private static XElement CreateElementWithId(string nodeName, JsonElement node, IEnumerable<object> children)
    {
        var el = new XElement(FB2Constants.Ns + nodeName, children);

        if (node.TryGetProperty("attrs", out var attrs))
        {
            if (nodeName == "section")
                SetAttr(el, "elementId", attrs, "id");
            else
                SetAttr(el, "id", attrs);
        }

        return el;
    }

    /// <summary>
    /// Устанавливает значение атрибута XML-элемента на основе свойства из JSON-объекта атрибутов.
    /// Поддерживает переопределение имени атрибута через параметр <paramref name="targetName"/>.
    /// Значение обрезается и проверяется на пустоту перед установкой.
    /// </summary>
    /// <param name="el">Целевой XML-элемент, которому будет добавлен атрибут.</param>
    /// <param name="name">Ключ, по которому ищется значение в JSON-объекте атрибутов.</param>
    /// <param name="attrs">JSON-объект, содержащий атрибуты (обычно из поля "attrs" узла).</param>
    /// <param name="targetName">Опциональное имя атрибута в результирующем XML. Если не задано, используется значение <paramref name="name"/>.</param>
    private static void SetAttr(XElement el, string name, JsonElement attrs, string targetName = "")
    {
        if (attrs.ValueKind != JsonValueKind.Object) return;

        if (attrs.TryGetProperty(name, out var prop))
        {
            // Используем GetRawText() и Trim, если это не строка, 
            // или GetString(), если это строка, чтобы избежать кавычек.
            string? val = prop.ValueKind == JsonValueKind.String
                ? prop.GetString()?.Trim()
                : prop.GetRawText().Trim();

            if (!string.IsNullOrWhiteSpace(val))
            {
                // Определяем имя атрибута только при наличии значения
                string finalName = string.IsNullOrWhiteSpace(targetName)
                    ? name
                    : targetName.Trim();
                if (!((finalName == "colspan" || finalName == "rowspan") && val == "1"))
                {
                    el.SetAttributeValue(finalName, val.Trim());
                }
            }
        }
    }

    /// <summary>
    /// Оборачивает текстовые узлы с учётом применённых стилей (жирный, курсив, ссылки и т.д.).
    /// Преобразует массив меток в цепочку вложенных XML-тегов.
    /// </summary>
    /// <param name="node">JSON-узел с текстом и массивом меток (marks).</param>
    /// <returns>Объект (обычно строка или XElement), обёрнутый в соответствующие теги стилей.</returns>
    private static object WrapTextWithMarks(JsonElement node)
    {
        node.TryGetProperty("text", out var textProp);
        string textValue = textProp.GetString() ?? "";

        if (!node.TryGetProperty("marks", out var marks) || marks.ValueKind != JsonValueKind.Array)
            return textValue;

        object result = textValue;

        foreach (var mark in marks.EnumerateArray())
        {
            mark.TryGetProperty("type", out var markTypeProp);
            string markType = markTypeProp.GetString() ?? "";
            mark.TryGetProperty("attrs", out var attrs);

            result = markType switch
            {
                "bold" => new XElement(FB2Constants.Ns + "strong", result),
                "italic" => new XElement(FB2Constants.Ns + "emphasis", result),
                "strikethrough" => new XElement(FB2Constants.Ns + "strikethrough", result),
                "code" => new XElement(FB2Constants.Ns + "code", result),
                "sub" => new XElement(FB2Constants.Ns + "sub", result),
                "sup" => new XElement(FB2Constants.Ns + "sup", result),
                "link" => CreateLinkFromMark(result, attrs), // attrs здесь JsonElement
                _ => result
            };
        }
        return result;
    }

    /// <summary>
    /// Создаёт секцию &lt;body name="notes"&gt;, содержащую все сноски книги.
    /// Каждая сноска добавляется как &lt;section&gt; с уникальным ID.
    /// </summary>
    /// <param name="footnotes">JSON-объект, где ключ — ID сноски, значение — её содержимое.</param>
    /// <returns>Элемент &lt;body&gt; с именем "notes" и вложенными сносками, или <see langword="null"/>, если нет данных.</returns>
    private XElement? BuildNotesBody(JsonElement footnotes)
    {
        // Проверка: footnotes должен быть объектом с полями
        if (footnotes.ValueKind != JsonValueKind.Object) return null;

        var notesBody = new XElement(FB2Constants.Ns + "body", new XAttribute("name", "notes"));

        notesBody.Add(new XElement(FB2Constants.Ns + "title",
            new XElement(FB2Constants.Ns + "p", "Примечания")
        ));

        bool hasAddedAnyContent = false;

        // EnumerateObject() заменяет footnotes.Properties()
        foreach (var property in footnotes.EnumerateObject())
        {
            string id = property.Name;
            JsonElement noteContent = property.Value;

            var section = new XElement(FB2Constants.Ns + "section", new XAttribute("id", id));

            var converted = ConvertNode(noteContent);
            if (converted != null)
            {
                var content = (converted is XElement temp && temp.Name == "temp")
                    ? temp.Nodes()
                    : (object)converted;

                section.Add(content);
                notesBody.Add(section);
                hasAddedAnyContent = true;
            }
        }

        return hasAddedAnyContent ? notesBody : null;
    }

    /// <summary>
    /// Добавляет один XML-элемент с текстовым содержимым, если значение не пустое.
    /// Используется для простых полей вроде &lt;title&gt;, &lt;publisher&gt; и т.п.
    /// </summary>
    /// <param name="parent">Родительский контейнер, в который добавляется элемент.</param>
    /// <param name="name">Имя создаваемого элемента.</param>
    /// <param name="token">Значение элемента в виде JSON-узла.</param>
    private static void AddTo(XContainer parent, XName name, JsonElement token)
    {
        if (token.ValueKind == JsonValueKind.Undefined || token.ValueKind == JsonValueKind.Null) return;

        var val = token.ToString()?.Trim();
        parent.Add(new XElement(name, val));
        //if (!string.IsNullOrWhiteSpace(val)) parent.Add(new XElement(name, val));
    }

    /// <summary>
    /// Добавляет один или несколько элементов, в зависимости от типа значения (массив или скаляр).
    /// Используется для полей, которые могут повторяться, например &lt;home-page&gt;.
    /// </summary>
    /// <param name="parent">Родительский контейнер.</param>
    /// <param name="name">Имя добавляемых элементов.</param>
    /// <param name="token">JSON-значение (массив или одиночное значение).</param>
    private static void AddMultipleTo(XContainer parent, XName name, JsonElement token)
    {
        if (token.ValueKind == JsonValueKind.Undefined || token.ValueKind == JsonValueKind.Null) return;

        if (token.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in token.EnumerateArray())
                AddTo(parent, name, item);
        }
        else
        {
            AddTo(parent, name, token);
        }
    }

    /// <summary>
    /// Добавляет один или несколько элементов &lt;sequence&gt; в указанный контейнер.
    /// Поддерживает как массив серий, так и одиночный объект.
    /// </summary>
    /// <param name="parent">Родительский элемент (например, &lt;title-info&gt;).</param>
    /// <param name="tagName">Имя тега, по умолчанию &lt;sequence&gt;.</param>
    /// <param name="token">JSON-данные о серии или массиве серий.</param>
    private static void AddSequences(XContainer parent, XName tagName, JsonElement token)
    {
        if (token.ValueKind == JsonValueKind.Undefined || token.ValueKind == JsonValueKind.Null) return;

        if (token.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in token.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                    AddSingleSequence(parent, tagName, item);
            }
        }
        else if (token.ValueKind == JsonValueKind.Object)
        {
            AddSingleSequence(parent, tagName, token);
        }
    }

    /// <summary>
    /// Добавляет один элемент &lt;sequence&gt; с атрибутами name и number.
    /// Используется внутренне методом <see cref="AddSequences"/>.
    /// </summary>
    /// <param name="parent">Контейнер, в который добавляется серия.</param>
    /// <param name="name">Имя тега, обычно &lt;sequence&gt;.</param>
    /// <param name="token">JSON-объект с полями name и number.</param>
    private static void AddSingleSequence(XContainer parent, XName name, JsonElement token)
    {
        if (token.ValueKind != JsonValueKind.Object) return;

        // Извлекаем имя (name в FB2 — обязательный атрибут)
        string? seqName = GetStringValue(token, "name");
        if (string.IsNullOrWhiteSpace(seqName)) return;

        var seqElement = new XElement(name, new XAttribute("name", seqName));

        // Номер серии
        if (token.TryGetProperty("number", out var numProp))
        {
            // Пробуем достать как число, если не вышло — как строку
            string? numStr = numProp.ValueKind == JsonValueKind.Number
                ? numProp.GetRawText()
                : numProp.GetString();

            if (!string.IsNullOrWhiteSpace(numStr) && int.TryParse(numStr, out int number))
            {
                seqElement.Add(new XAttribute("number", number));
            }
        }
        parent.Add(seqElement);
    }

    /// <summary>
    /// Универсальный метод для добавления персон (авторов, переводчиков) в указанный элемент.
    /// Поддерживает как одиночные объекты, так и массивы.
    /// </summary>
    /// <param name="parent">Родительский элемент (например, &lt;title-info&gt;).</param>
    /// <param name="tagName">Имя тега персоны: &lt;author&gt;, &lt;translator&gt;.</param>
    /// <param name="token">JSON-данные о персоне или массиве персон.</param>
    private static void AddPersons(XContainer parent, XName tagName, JsonElement token)
    {
        if (token.ValueKind == JsonValueKind.Undefined || token.ValueKind == JsonValueKind.Null) return;

        // Создаем список элементов для итерации
        var persons = token.ValueKind == JsonValueKind.Array
            ? (IEnumerable<JsonElement>)token.EnumerateArray()
            : [token]; // Массив эффективнее, чем List, для одного элемента
        foreach (var p in persons)
        {
            if (p.ValueKind != JsonValueKind.Object) continue;

            var personEl = new XElement(tagName);

            p.TryGetProperty("firstName", out var fn);
            AddTo(personEl, FB2Constants.Ns + "first-name", fn);

            p.TryGetProperty("middleName", out var mn);
            AddTo(personEl, FB2Constants.Ns + "middle-name", mn);

            p.TryGetProperty("lastName", out var ln);
            AddTo(personEl, FB2Constants.Ns + "last-name", ln);

            p.TryGetProperty("nickname", out var nn);
            AddTo(personEl, FB2Constants.Ns + "nickname", nn);

            p.TryGetProperty("homePage", out var hp);
            AddMultipleTo(personEl, FB2Constants.Ns + "home-page", hp);

            p.TryGetProperty("email", out var em);
            AddMultipleTo(personEl, FB2Constants.Ns + "email", em);

            p.TryGetProperty("id", out var idNode);
            AddTo(personEl, FB2Constants.Ns + "id", idNode);

            // Добавляем, если есть хоть какой-то текст внутри
            if (personEl.Elements().Any(e => !string.IsNullOrWhiteSpace(e.Value)))
            {
                // Атрибут id (если есть в объекте)
                if (idNode.ValueKind == JsonValueKind.String)
                {
                    var idVal = idNode.GetString();
                    if (!string.IsNullOrWhiteSpace(idVal))
                        personEl.Add(new XAttribute("id", idVal));
                }
                parent.Add(personEl);
            }
        }
    }

    /// <summary>
    /// Добавляет элемент &lt;date&gt; с текстовым значением и опциональным машинным атрибутом value.
    /// Используется в &lt;title-info&gt;, &lt;document-info&gt; и &lt;poem&gt;.
    /// </summary>
    /// <param name="parent">Родительский элемент.</param>
    /// <param name="name">Имя создаваемого тега, обычно &lt;date&gt;.</param>
    /// <param name="textToken">Отображаемое значение даты.</param>
    /// <param name="valueToken">Машинно-читаемое значение (ISO-формат).</param>
    private static void AddDate(XContainer parent, XName name, JsonElement textToken, JsonElement valueToken)
    {
        string? dateText = textToken.ValueKind == JsonValueKind.String ? textToken.ToString()?.Trim() : null;
        string? dateValue = valueToken.ValueKind == JsonValueKind.String ? valueToken.ToString()?.Trim() : null;

        if (string.IsNullOrEmpty(dateText) && string.IsNullOrEmpty(dateValue))
            return;

        var dateEl = new XElement(name, dateText ?? dateValue!);

        if (!string.IsNullOrEmpty(dateValue))
            dateEl.Add(new XAttribute("value", dateValue));

        parent.Add(dateEl);
    }

    /// <summary>
    /// Создаёт элемент &lt;date&gt; внутри стихотворения с возможностью вложенного форматирования.
    /// Поддерживает как простой текст, так и rich-контент.
    /// </summary>
    /// <param name="node">JSON-узел с данными о дате.</param>
    /// <returns>Элемент &lt;date&gt; с атрибутом value и содержимым.</returns>
    private XElement CreateDate(JsonElement node)
    {
        node.TryGetProperty("attrs", out var attrs);
        attrs.TryGetProperty("value", out var valueProp);
        string dateValue = valueProp.GetString()?.Trim() ?? "";

        List<object> children = [];
        if (node.TryGetProperty("content", out var rawContent) && rawContent.ValueKind == JsonValueKind.Array)
        {
            foreach (var n in rawContent.EnumerateArray())
            {
                var converted = ConvertNode(n);
                if (converted != null) ExtractContent(children, converted);
            }
        }

        XElement dateEl;
        if (children.Count > 0)
        {
            dateEl = new XElement(FB2Constants.Ns + "date", children.ToArray());
        }
        else
        {
            dateEl = new XElement(FB2Constants.Ns + "date", dateValue);
        }

        if (!string.IsNullOrWhiteSpace(dateValue))
        {
            dateEl.Add(new XAttribute("value", dateValue));
        }

        return dateEl;
    }

    /// <summary>
    /// Создаёт элемент &lt;image&gt; с ссылкой на бинарные данные через FB2Constants.Xlink:href.
    /// Автоматически извлекает Base64-данные и сохраняет их в кэш.
    /// </summary>
    /// <param name="node">JSON-узел с атрибутами изображения (src, href, title).</param>
    /// <param name="forcedId">Опциональный ID изображения, переопределяющий href.</param>
    /// <returns>Элемент &lt;image&gt; или комментарий при ошибке.</returns>
    private object? CreateImage(JsonElement node, string? forcedId = null)
    {
        if (node.ValueKind != JsonValueKind.Object) return null;

        // Tiptap обычно вкладывает всё в attrs.
        if (!node.TryGetProperty("attrs", out var attrs))
        {
            attrs = node;
        }

        string? rawData = attrs.TryGetProperty("src", out var srcProp) ? srcProp.GetString() : null;
        string? rawHref = attrs.TryGetProperty("href", out var hrefProp) ? hrefProp.GetString() : null;
        string? title = attrs.TryGetProperty("title", out var titleProp) ? titleProp.GetString() : null;
        string? id = attrs.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;


        // 1. Очистка ID
        string lookupId = (rawHref ?? "").Replace("#", "").Trim();
        string finalId = (forcedId ?? lookupId).Trim();

        if (string.IsNullOrEmpty(finalId))
            return new XComment(" Image identifier is empty ");

        if (string.IsNullOrEmpty(rawData)) return null;

        // 2. Парсинг Data URL
        string base64Only;
        string contentType = "image/jpeg";

        if (rawData.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int commaIndex = rawData.IndexOf(',');
            if (commaIndex == -1) return new XComment(" Invalid Data URL: comma missing ");

            string header = rawData[..commaIndex];
            base64Only = rawData[(commaIndex + 1)..];

            int semiColonIndex = header.IndexOf(';');
            if (semiColonIndex > 5)
            {
                contentType = header.Substring(5, semiColonIndex - 5);
            }
        }
        else
        {
            base64Only = rawData;
        }

        // 3. Запись в кэш
        images.Store(base64Only, contentType, finalId, finalId);

        // 4. Формирование XML
        var img = new XElement(FB2Constants.Ns + "image",
            new XAttribute(FB2Constants.Xlink + "href", "#" + finalId)
        );

        if (!string.IsNullOrWhiteSpace(title))
            img.Add(new XAttribute("alt", title));

        if (!string.IsNullOrWhiteSpace(id))
            img.Add(new XAttribute("id", id));

        return img;
    }

    /// <summary>
    /// Создаёт гиперссылку &lt;a&gt; на основе данных из JSON.
    /// Поддерживает обычные ссылки и сноски (через rel="footnote").
    /// </summary>
    /// <param name="content">Содержимое ссылки (текст или вложенные элементы).</param>
    /// <param name="attrs">Атрибуты ссылки: href, rel, target.</param>
    /// <returns>Элемент &lt;a&gt; с соответствующими атрибутами и содержимым.</returns>
    private static object CreateLinkFromMark(object content, JsonElement attrs)
    {
        if (attrs.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return content;

        string href = GetStringValue(attrs, "href");
        if (string.IsNullOrWhiteSpace(href))
            return content;

        bool isFootnote = GetStringValue(attrs, "rel") == "footnote";

        string internalHref = href.StartsWith('#') ? href : "#" + href;

        // Создаём элемент с атрибутами сразу — без дублирования
        var linkEl = new XElement(FB2Constants.Ns + "a",
            new XAttribute(FB2Constants.Xlink + "href", internalHref),
            isFootnote ? new XAttribute("type", "note") : null,
            content
        );

        return linkEl;
    }

    /// <summary>
    /// Безопасно извлекает trimmed строковое значение свойства.
    /// Возвращает "" если свойство отсутствует или имеет нестроковый тип.
    /// </summary>
    private static string GetStringValue(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop)
            || prop.ValueKind != JsonValueKind.String)
            return "";

        return prop.GetString()?.Trim() ?? "";
    }

}