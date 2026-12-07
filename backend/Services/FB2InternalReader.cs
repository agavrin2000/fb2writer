using System.Xml.Linq;
using System.Globalization;


namespace FB2Writer.Services;

internal sealed class FB2InternalReader(FB2ImageStore images)
{
    /// <summary>Соответствие имён блочных контейнеров FB2 типам узлов TipTap.</summary>
    private static readonly Dictionary<string, string> ContainerTypeMap = new(StringComparer.Ordinal)
    {
        ["title"] = "fb2Title",
        ["epigraph"] = "fb2Epigraph",
        ["cite"] = "fb2Cite",
        ["poem"] = "fb2Poem",
        ["stanza"] = "fb2Stanza",
        ["table"] = "table",
        ["tr"] = "tableRow",
    };

    /// <summary>Соответствие имён текстовых блоков FB2 типам узлов TipTap.</summary>
    private static readonly Dictionary<string, string> TextBlockTypeMap = new(StringComparer.Ordinal)
    {
        ["p"] = "paragraph",
        ["text-author"] = "fb2TextAuthor",
        ["subtitle"] = "fb2Subtitle",
        ["v"] = "fb2V",
        ["th"] = "tableHeader",
        ["td"] = "tableCell",
    };

    /// <summary>Атрибуты ячеек таблицы, которые в JSON должны быть числами, а не строками.</summary>
    private static readonly string[] NumericAttributes = ["colspan", "rowspan"];

    /// <summary>
    /// Разделяемый пустой список марок. <see cref="ProcessInline"/> только читает его,
    /// не мутирует, поэтому один экземпляр безопасен для всех вызовов.
    /// </summary>
    private static readonly List<TipTapMark> NoMarks = [];

    public Fb2BookExport Read(Stream stream, string fileName)
    {
        XDocument doc = XDocument.Load(stream);
        FB2Validator.Validate(doc);
        images.LoadFrom(doc);

        // --- ПАРСИНГ МЕТАИНФОРМАЦИИ ---
        var description = FindLocalDescendant(doc, "description");

        var titleInfo = FindLocal(description, "title-info");
        var srcTitleInfo = FindLocal(description, "src-title-info");
        var docInfo = FindLocal(description, "document-info");
        var pubInfo = FindLocal(description, "publish-info");
        //var customInfo = FindLocal(description, "custom-info");


        // --- ПАРСИНГ АННОТАЦИЙ И ИСТОРИИ СОЗДАНИЯ ---
        var annotationNodes = ParseNodes(titleInfo, FB2Constants.Ns + "annotation");
        var srcTitleInfoAnnotationNodes = ParseNodes(srcTitleInfo, FB2Constants.Ns + "annotation");
        var historyNodes = ParseNodes(docInfo, FB2Constants.Ns + "history");

        // --- ПАРСИНГ ПРИМЕЧАНИЙ ---
        var notesBody = doc.Descendants(FB2Constants.Ns + "body")
         .FirstOrDefault(x => string.Equals(x.Attribute("name")?.Value, "notes", StringComparison.OrdinalIgnoreCase));

        var footnotesList = new Dictionary<string, TipTapDoc>();

        if (notesBody != null)
        {
            foreach (var section in notesBody.Elements(FB2Constants.Ns + "section"))
            {
                var id = section.Attribute("id")?.Value;
                if (string.IsNullOrEmpty(id)) continue;

                var notesNodes = new List<TipTapNode>();
                ParseElement(section, notesNodes);

                footnotesList[id] = new TipTapDoc(Type: "doc", Content: notesNodes);
            }
        }

        // --- ПАРСИНГ КОНТЕНТА ---

        // Извлекаем контент
        var contentNodes = new List<TipTapNode>();
        var body = doc.Descendants(FB2Constants.Ns + "body")
            .FirstOrDefault(x => !string.Equals(x.Attribute("name")?.Value, "notes", StringComparison.OrdinalIgnoreCase));

        if (body != null)
        {
            // Создаем узел body вручную и вызываем парсинг его контента
            var bodyContent = new List<TipTapNode> { new(Type: "fb2Placeholder") };
            ParseElement(body, bodyContent);

            contentNodes.Add(new TipTapNode(
                Type: "fb2BodySection",
                Attrs: new Dictionary<string, object?>
                {
                    ["level"] = 1,
                    ["sectionId"] = Guid.NewGuid().ToString()
                }, Content: bodyContent
            ));
        }

        return new Fb2BookExport(
                        Metadata: new Fb2Metadata(
                            TitleInfo: new Fb2TitleInfo(// Данные о произведении
                                Genres: titleInfo?.Elements().Where(x => x.Name.LocalName == "genre").Select(x => x.Value).ToListOrNull(),
                                Authors: ParsePersons(titleInfo, "author"),
                                Title: (string?)titleInfo?.Element(FB2Constants.Ns + "book-title"),
                                Annotation: annotationNodes.Count > 0 ? new TipTapDoc(Type: "doc", Content: annotationNodes) : null, // Аннотация возвращается в формате TipTap JSON
                                Keywords: (string?)titleInfo?.Element(FB2Constants.Ns + "keywords"),
                                Date: (string?)titleInfo?.Element(FB2Constants.Ns + "date"),
                                DateValue: (string?)titleInfo?.Element(FB2Constants.Ns + "date")?.Attribute("value")?.Value,
                                CoverPage: images.Resolve(titleInfo?.Element(FB2Constants.Ns + "coverpage")?.Element(FB2Constants.Ns + "image")?.Attribute(FB2Constants.Xlink + "href")?.Value),
                                Lang: (string?)titleInfo?.Element(FB2Constants.Ns + "lang"),
                                SrcLang: (string?)titleInfo?.Element(FB2Constants.Ns + "src-lang"),
                                Translators: ParsePersons(titleInfo, "translator"),
                                Sequence: titleInfo?.Elements(FB2Constants.Ns + "sequence").Select(x => new Fb2Sequence(
                                    Name: (string?)x.Attribute("name"),
                                    Number: (string?)x.Attribute("number")
                                )).ToListOrNull()
                            ),
                            SrcTitleInfo: new Fb2TitleInfo(// Данные о произведении на языке оригинала
                                Genres: srcTitleInfo?.Elements(FB2Constants.Ns + "genre").Select(x => x.Value).ToListOrNull(),
                                Authors: ParsePersons(srcTitleInfo, "author"),
                                Title: (string?)srcTitleInfo?.Element(FB2Constants.Ns + "book-title"),
                                Annotation: srcTitleInfoAnnotationNodes.Count > 0 ? new TipTapDoc(Type: "doc", Content: srcTitleInfoAnnotationNodes) : null,// Аннотация возвращается в формате TipTap JSON
                                Keywords: (string?)srcTitleInfo?.Element(FB2Constants.Ns + "keywords"),
                                Date: (string?)srcTitleInfo?.Element(FB2Constants.Ns + "date"),
                                DateValue: srcTitleInfo?.Element(FB2Constants.Ns + "date")?.Attribute("value")?.Value,
                                CoverPage: images.Resolve(srcTitleInfo?.Element(FB2Constants.Ns + "coverpage")?.Element(FB2Constants.Ns + "image")?.Attribute(FB2Constants.Xlink + "href")?.Value),
                                Lang: (string?)srcTitleInfo?.Element(FB2Constants.Ns + "lang"),
                                SrcLang: (string?)srcTitleInfo?.Element(FB2Constants.Ns + "src-lang"),
                                Translators: ParsePersons(srcTitleInfo, "translator"),
                                Sequence: srcTitleInfo?.Elements(FB2Constants.Ns + "sequence").Select(x => new Fb2Sequence(
                                        Name: (string?)x.Attribute("name"),
                                        Number: (string?)x.Attribute("number")
                                    )).ToListOrNull()
                            ),
                            DocumentInfo: new Fb2DocumentInfo(// Данные о документе
                                Authors: ParsePersons(docInfo),
                                Program: (string?)docInfo?.Element(FB2Constants.Ns + "program-used"),
                                Date: (string?)docInfo?.Element(FB2Constants.Ns + "date"),
                                DateValue: (string?)docInfo?.Element(FB2Constants.Ns + "date")?.Attribute("value"),
                                Id: (string?)docInfo?.Element(FB2Constants.Ns + "id"),
                                SrcUrl: (string?)docInfo?.Element(FB2Constants.Ns + "src-url"),
                                SrcOcr: (string?)docInfo?.Element(FB2Constants.Ns + "src-ocr"),
                                Version: (string?)docInfo?.Element(FB2Constants.Ns + "version"),
                                History: historyNodes.Count > 0 ? new TipTapDoc(Type: "doc", Content: historyNodes) : null
                            ),
                            PublishInfo: new Fb2PublishInfo(// Данные об издательстве
                                BookName: (string?)pubInfo?.Element(FB2Constants.Ns + "book-name"),
                                Publisher: (string?)pubInfo?.Element(FB2Constants.Ns + "publisher"),
                                City: (string?)pubInfo?.Element(FB2Constants.Ns + "city"),
                                Year: (string?)pubInfo?.Element(FB2Constants.Ns + "year"),
                                ISBN: (string?)pubInfo?.Element(FB2Constants.Ns + "isbn"),
                                Sequence: pubInfo?.Elements(FB2Constants.Ns + "sequence").Select(x => new Fb2Sequence(
                                            Name: (string?)x.Attribute("name"),
                                            Number: (string?)x.Attribute("number")
                                        )).ToListOrNull()
                            ),
                            // Произвольная информация
                            CustomInfo: new Fb2CustomInfo(
                                CustomItems: description?.Elements().Where(x => x.Name.LocalName == "custom-info").Select(x => new Fb2CustomItem(
                                    InfoType: (string?)x.Attribute("info-type"),
                                    Value: x.Value
                                )).ToListOrNull()
                            )
                        ),
                    Content: new TipTapDoc(Type: "doc", Content: contentNodes), // Контент, включая картинки
                    Footnotes: footnotesList, // Передаем список сносок отдельно
                    FilePath: fileName // Полный путь к файлу для сохранения
        );
    }

    // --- Namespace-aware вспомогательные методы  ---

    /// <summary>
    /// Находит первый дочерний элемент с указанным локальным именем (без учёта пространства имён).
    /// </summary>
    private static XElement? FindLocal(XContainer? container, string localName) =>
        container?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    /// <summary>
    /// Находит первый элемент с указанным локальным именем в поддереве.
    /// </summary>
    private static XElement? FindLocalDescendant(XContainer container, string localName) =>
        container.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);

    /// <summary>
    /// Парсит информацию о персонах: авторах, переводчиках.
    /// </summary>
    /// <param name="parent">Элемент XML, дочерние узлы которого обрабатываются.</param>
    /// <param name="personType">Тип персоны: author или translator.</param>
    private List<PersonInfo> ParsePersons(XElement? parent, string personType) =>
        parent?.Elements(FB2Constants.Ns + personType)
            .Select(ParsePerson).ToListOrNull() ?? [];

    private PersonInfo ParsePerson(XElement a) => new(
        FirstName: a.Element(FB2Constants.Ns + "first-name")?.Value,
        LastName: a.Element(FB2Constants.Ns + "last-name")?.Value,
        MiddleName: a.Element(FB2Constants.Ns + "middle-name")?.Value,
        Nickname: a.Element(FB2Constants.Ns + "nickname")?.Value,
        HomePages: a.Elements(FB2Constants.Ns + "home-page").Select(x => x.Value).ToListOrNull(),
        Emails: a.Elements(FB2Constants.Ns + "email").Select(x => x.Value).ToListOrNull(),
        Id: a.Element(FB2Constants.Ns + "id")?.Value
    );

    /// <summary>
    /// Парсит информацию о текстовых блоках.
    /// </summary>
    /// <param name="parent">Элемент XML, дочерние узлы которого обрабатываются.</param>
    /// <param name="name">Локальное имя текстового блока.</param>
    private List<TipTapNode> ParseNodes(XElement? parent, XName name)
    {
        if (parent == null || !parent.HasElements) return [];
        var target = parent.Element(name);
        if (target == null) return [];
        var nodes = new List<TipTapNode>();
        ParseElement(target, nodes);
        return nodes;
    }

    /// <summary>
    /// Рекурсивно парсит структуру FB2-документа и преобразует её в объектную модель TipTap.
    /// </summary>
    /// <param name="container">Элемент XML, дочерние узлы которого обрабатываются.</param>
    /// <param name="nodes">Список, в который добавляются преобразованные узлы.</param>
    /// <param name="depth">Глубина вложенности секций от корня <c>&lt;body&gt;</c>. Передаётся
    /// вместо обхода <c>Ancestors()</c> — O(1) вместо O(depth) на каждый элемент.</param>
    private void ParseElement(XElement container, List<TipTapNode> nodes, int depth = 0)
    {
        foreach (var el in container.Elements())
        {
            switch (el.Name.LocalName)
            {
                case "section":
                    ParseSection(el, nodes, depth);
                    break;

                case "empty-line":
                    nodes.Add(new TipTapNode(Type: "paragraph", Text: ""));
                    break;

                case "image":
                    AddBlockImage(el, nodes);
                    break;

                default:
                    if (ContainerTypeMap.TryGetValue(el.Name.LocalName, out string? containerType))
                        AddContainerNode(el, nodes, containerType, depth);
                    else if (TextBlockTypeMap.TryGetValue(el.Name.LocalName, out string? textType))
                        AddTextNode(el, nodes, textType);
                    // Неизвестные теги FB2 намеренно игнорируются: они не имеют
                    // представления в модели редактора и были бы потеряны при обратном сохранении.
                    break;
            }
        }
    }

    /// <summary>
    /// Обрабатывает &lt;section&gt;: ограничивает уровень вложенности и рекурсивно
    /// заполняет содержимое секции.
    /// </summary>
    private void ParseSection(XElement el, List<TipTapNode> nodes, int depth)
    {
        // Пустые секции не несут контента и в редакторе превращались бы в «фантомы».
        if (!el.HasElements) return;

        int level = Math.Clamp(depth + 1, 1, 6);

        var sectionContent = new List<TipTapNode>();
        ParseElement(el, sectionContent, level);

        nodes.Add(new TipTapNode(
            Type: "fb2Section",
            Attrs: new Dictionary<string, object?>
            {
                // +1: уровень секции отображается заголовком на ступень выше (h2..h7).
                ["level"] = level + 1,
                ["sectionId"] = Guid.NewGuid().ToString(),
                ["elementId"] = el.Attribute("id")?.Value
            },
            Content: sectionContent));
    }

    /// <summary>
    /// Добавляет узел-контейнер (цитата, стих, таблица и т.п.) с рекурсивно разобранным содержимым.
    /// Пустые контейнеры отбрасываются — согласованно с <see cref="ParseSection"/>: они создают
    /// в редакторе пустые блоки и не несут смысловой нагрузки.
    /// </summary>
    /// <param name="el">Элемент FB2, дочерние узлы которого разбираются рекурсивно.</param>
    /// <param name="nodes">Список, в который добавляется созданный узел.</param>
    /// <param name="nodeType">Тип узла TipTap из <see cref="ContainerTypeMap"/>.</param>
    /// <param name="depth">Глубина секций от &lt;body&gt;. Контейнеры уровень не повышают —
    /// значение передаётся рекурсии без изменений.</param>
    private void AddContainerNode(XElement el, List<TipTapNode> nodes, string nodeType, int depth)
    {
        // Ранний выход для <cite />, <stanza /> и т.п. — без рекурсии и лишнего списка.
        if (!el.HasElements) return;

        var content = new List<TipTapNode>();
        ParseElement(el, content, depth);

        // Дочерние теги есть, но все они не имеют представления в модели редактора.
        if (content.Count == 0) return;

        nodes.Add(new TipTapNode(
            Type: nodeType,
            Attrs: BuildAttributes(el),
            Content: content));
    }

    /// <summary>
    /// Добавляет текстовый блок (абзац, стих, ячейку таблицы) с инлайновым содержимым.
    /// </summary>
    /// <param name="el">Элемент FB2, содержимое которого разбирается.</param>
    /// <param name="nodes">Список, в который добавляется созданный узел.</param>
    /// <param name="nodeType">Тип узла TipTap из <see cref="TextBlockTypeMap"/>.</param>
    /// <remarks>
    /// В отличие от <see cref="AddContainerNode"/>, пустые текстовые блоки сохраняются намеренно:
    /// пустой абзац — это видимая пустая строка, а пустая &lt;td&gt; — необходимая ячейка таблицы.
    /// Их отбрасывание сломало бы вёрстку и round-trip.
    /// </remarks>
    private void AddTextNode(XElement el, List<TipTapNode> nodes, string nodeType)
    {
        var inlineContent = new List<TipTapNode>();

        // Пустые <td/>, <p/> встречаются часто — не создаём итератор на пустом элементе.
        if (el.FirstNode is not null)
        {
            foreach (var child in el.Nodes())
                ProcessInline(child, inlineContent, NoMarks);
        }

        Dictionary<string, object?>? attrs = BuildAttributes(el);

        if (attrs is not null && (nodeType == "tableHeader" || nodeType == "tableCell"))
            NormalizeNumericAttributes(attrs);

        nodes.Add(new TipTapNode(Type: nodeType, Attrs: attrs, Content: inlineContent));
    }

    /// <summary>
    /// Добавляет блочное изображение, подставляя Base64-данные из кэша.
    /// Блоки с пустой ссылкой или без resolved-объекта &lt;binary&gt; пропускаются.
    /// </summary>
    /// <param name="el">Элемент &lt;image&gt;.</param>
    /// <param name="nodes">Список, в который добавляется созданный узел.</param>
    private void AddBlockImage(XElement el, List<TipTapNode> nodes)
    {
        if (BuildImageAttrs(el) is { } attrs)
            nodes.Add(new TipTapNode(Type: "fb2BlockImage", Attrs: attrs));
    }

    /// <summary>
    /// Собирает атрибуты элемента в словарь для TipTap <c>attrs</c>.
    /// Возвращает <see langword="null"/>, когда атрибутов нет, чтобы не сериализовать пустой объект.
    /// </summary>
    private static Dictionary<string, object?>? BuildAttributes(XElement el) =>
        el.HasAttributes
            ? el.Attributes().ToDictionary(a => a.Name.LocalName, a => (object?)a.Value)
            : null;

    /// <summary>
    /// Приводит значения атрибутов <c>colspan</c>/<c>rowspan</c> к <see cref="int"/>.
    /// Некорректное значение заменяется на 1 — минимально допустимый span.
    /// </summary>
    private static void NormalizeNumericAttributes(Dictionary<string, object?> attrs)
    {
        foreach (string key in NumericAttributes)
        {
            if (!attrs.TryGetValue(key, out object? raw)) continue;

            attrs[key] = int.TryParse(raw?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : 1;
        }
    }

    /// <summary>
    /// Собирает атрибуты изображения для TipTap-узла.
    /// Возвращает <see langword="null"/>, если ссылка пуста либо в документе нет
    /// соответствующего &lt;binary&gt; — такие изображения в редакторе не отображаются.
    /// </summary>
    /// <param name="el">Элемент &lt;image&gt;.</param>
    /// <returns>Словарь атрибутов (src, href, опционально title) или <see langword="null"/>.</returns>
    private Dictionary<string, object?>? BuildImageAttrs(XElement el)
    {
        string? href = el.Attribute(FB2Constants.Xlink + "href")?.Value;
        if (string.IsNullOrWhiteSpace(href)) return null;

        string src = images.Resolve(href);
        if (string.IsNullOrEmpty(src)) return null;

        var attrs = new Dictionary<string, object?>
        {
            ["src"] = src,
            ["href"] = href
        };

        // Схема FB2 задаёт подпись через alt (без пространства имён);
        // FB2Constants.Xlink:title встречается реже, но тоже допустим.
        string? caption = el.Attribute("alt")?.Value ?? el.Attribute("title")?.Value;
        if (!string.IsNullOrWhiteSpace(caption))
            attrs["title"] = caption;

        return attrs;
    }

    /// <summary>
    /// Рекурсивно разбирает инлайновое содержимое элемента FB2 (текст, стили, ссылки, изображения)
    /// в плоский список узлов TipTap. Метки форматов (<c>emphasis</c>, <c>strong</c> и т.п.)
    /// накапливаются по пути вглубь и присваиваются текстовым листьям.
    /// </summary>
    /// <param name="node">Текущий XML-узел (XNode).</param>
    /// <param name="container">Список, в который добавляются разобранные узлы.</param>
    /// <param name="activeMarks">Метки, накопленные от корня инлайна. Список не мутируется —
    /// на каждом уровне создаётся новый, поэтому его безопасно разделять между всеми
    /// текстовыми листьями одного уровня.</param>
    private void ProcessInline(XNode node, List<TipTapNode> container, List<TipTapMark> activeMarks)
    {
        if (node is XText text)
        {
            AppendText(text.Value, container, activeMarks);
            return;
        }

        if (node is not XElement el)
            return;
        switch (el.Name.LocalName)
        {
            case "image":
                if (BuildImageAttrs(el) is { } attrs)
                    container.Add(new TipTapNode(Type: "fb2InlineImage", Attrs: attrs));
                return;

            case "a" or "xref" when BuildLinkMark(el) is { } linkMark:
                ProcessInlineChildren(el, container, [.. activeMarks, linkMark]);
                return;

            case "emphasis":
            case "strong":
            case "sub":
            case "sup":
            case "code":
                var mark = new TipTapMark(Type: el.Name.LocalName switch
                {
                    "emphasis" => "italic",
                    "strong" => "bold",
                    "sub" => "subscript",
                    "sup" => "superscript",
                    _ => "code",
                });
                ProcessInlineChildren(el, container, [.. activeMarks, mark]);
                return;

            default:
                // Неизвестные инлайн-теги (<style>, <tab>, <nonl>) разворачиваются без метки,
                // сохраняя текстовое содержимое.
                ProcessInlineChildren(el, container, activeMarks);
                break;
        }
    }

    /// <summary>Рекурсивно разбирает дочерние узлы элемента с накопленными метками.</summary>
    private void ProcessInlineChildren(XElement el, List<TipTapNode> container, List<TipTapMark> marks)
    {
        foreach (var child in el.Nodes())
            ProcessInline(child, container, marks);
    }

    /// <summary>
    /// Строит метку ссылки из &lt;a&gt; или &lt;xref&gt;. Возвращает <see langword="null"/>,
    /// если FB2Constants.Xlink:href пуст — ссылка без цели не является ссылкой.
    /// </summary>
    private static TipTapMark? BuildLinkMark(XElement el)
    {
        string href = el.Attribute(FB2Constants.Xlink + "href")?.Value ?? "";
        if (string.IsNullOrWhiteSpace(href))
            return null;

        bool isNote = el.Attribute("type")?.Value == "note";
        return new TipTapMark(
            Type: "link",
            Attrs: new Dictionary<string, string?>
            {
                ["href"] = href,
                ["target"] = "_blank", // Стандарт для ссылок
                ["rel"] = isNote ? "footnote" : "noreferrer"
            });
    }

    /// <summary>
    /// Добавляет текстовый лист, отфильтровывая только «декоративные» пробелы форматирования.
    /// </summary>
    private static void AppendText(string value, List<TipTapNode> container, List<TipTapMark> activeMarks)
    {
        // Пустые узлы не создаются; переводы строк/отступы после pretty-print — тоже.
        // Одиночные пробелы между тегами осмысленны ("<strong>a</strong> <strong>b</strong>"),
        // их отбрасывать нельзя — слова слились бы в одно.
        if (value.Length == 0 || (string.IsNullOrWhiteSpace(value) && value.Contains('\n')))
            return;

        container.Add(new TipTapNode(
            Type: "text",
            Text: value,
            Marks: activeMarks.Count > 0 ? activeMarks : null));
    }

}