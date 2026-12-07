using System.Text.Json;
using Photino.NET;

namespace FB2Writer.Services;

/// <summary>
/// Центральный компонент приложения, отвечающий за обработку входящих сообщений из веб-интерфейса (frontend).
/// Организует маршрутизацию команд, взаимодействие с <see cref="FileService"/> и отправку ответов обратно.
/// Является связующим звеном между UI и бизнес-логикой.
/// <param name="window">Экземпляр окна Photino, используемый для отправки сообщений во frontend.</param>
/// <param name="fileService">Сервис для выполнения операций с файлами: открытие, сохранение, выбор изображений.</param>
/// <param name="initialFile">Опциональный путь к файлу, который должен быть загружен сразу после запуска приложения.</param>

/// </summary>
public class MessageHub(PhotinoWindow window, FileService fileService, string? initialFile)
{
    /// <summary>
    /// Флаг, определяющий необходимость подтверждения выхода из приложения
    /// По умолчанию: выход  без подтверждения запрещен
    /// </summary>
    public bool CanClose { get; set; }

    /// <summary>
    /// Хранит путь к последней использованной директории для открытия или сохранения файлов.
    /// Используется для улучшения пользовательского опыта, запоминая место предыдущей операции.
    /// Инициализируется папкой "Мои документы".
    /// </summary>
    private string? _lastUsedPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);


    /// <summary>
    /// Обработчик входящих сообщений.
    /// </summary>
    public void Handle(object? sender, string message)
    {
        _ = HandleAsync(sender, message);
    }

    /// <summary>
    /// Основной метод, принимающий и обрабатывающий все входящие сообщения из веб-интерфейса.
    /// Парсит JSON-сообщение, определяет тип команды и вызывает соответствующий обработчик.
    /// Обрабатывает ошибки на уровне диспетчера и отправляет их во frontend.
    /// </summary>
    /// <param name="sender">Источник события (обычно не используется).</param>
    /// <param name="message">JSON-строка, содержащая команду в формате { "type": "command", "payload": {...} }.</param>
    public async Task HandleAsync(object? sender, string message)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(message);
            JsonElement root = doc.RootElement;

            string command = root.GetProperty("type").GetString() ?? "";

            if (string.IsNullOrWhiteSpace(command))
            {
                Console.WriteLine("[C# Empty Command received]");
                return;
            }
            root.TryGetProperty("payload", out JsonElement payload);

            switch (command)
            {
                case "app-ready":
                    await HandleAppReady().ConfigureAwait(false);
                    break;

                case "open-file":
                    await HandleOpenFile().ConfigureAwait(false);
                    break;

                case "save-file":
                    await HandleSaveFile(payload).ConfigureAwait(false);
                    break;

                case "export-epub":
                    await HandleEpubExport(payload).ConfigureAwait(false);
                    break;

                case "select-image":
                    await HandleSelectImage(payload).ConfigureAwait(false);
                    break;

                case "close-app":
                    HandleCloseApp();
                    break;

                case "set-file-name":
                    UpdateWindowTitle(payload.GetString() ?? "");
                    break;

                default:
                    Console.WriteLine($"[C# Unknown Command]: {command}");
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[C# Error]: {ex.Message}");
            Emit("error", ex.Message);
        }
    }

    /// <summary>
    /// Обрабатывает команду "app-ready" — сигнал от frontend о том, что приложение готово к работе.
    /// Отправляет информацию о приложении и, при наличии, автоматически загружает переданный при запуске файл.
    /// </summary>
    private async Task HandleAppReady()
    {
        // 1. Инфо о приложении
        Emit("app-info", new AppDetails(AppInfo.FriendlyName, AppInfo.Version));

        // 2. Открытие переданного файла
        if (!string.IsNullOrEmpty(initialFile))
        {
            Emit("fb2-content", await fileService.LoadFileByPathAsync(initialFile));
            UpdateWindowTitle(initialFile);
            initialFile = null;
        }
        else
        {
            Emit("cancel-loading");
        }
    }

    /// <summary>
    /// Обрабатывает команду "open-file" — запрос на открытие FB2-файла.
    /// Открывает нативный диалог выбора файла, загружает содержимое и отправляет его во frontend.
    /// </summary>
    private async Task HandleOpenFile()
    {
        string? path = await ChooseFileAsync(
            "Выберите книгу",
            [("Книги FB2", ["fb2", "fb2.zip"]), ("Все файлы", ["*"])],
            "open"
        ).ConfigureAwait(false);

        if (string.IsNullOrEmpty(path))
        {
            Emit("cancel-loading");
            return;
        }

        Emit("start-loading", Path.GetFileName(path));
        Emit("fb2-content", await fileService.LoadFileByPathAsync(path).ConfigureAwait(false));
        UpdateWindowTitle(path);
    }

    /// <summary>
    /// Обрабатывает команду "save-file" — запрос на сохранение текущего документа.
    /// Если путь не указан, открывается диалог выбора места сохранения.
    /// Выполняет сохранение через <see cref="FileService"/> и уведомляет об успехе.
    /// </summary>
    /// <param name="payload">JSON-элемент с данными для сохранения, включая содержимое и опциональный путь.</param>
    private async Task HandleSaveFile(JsonElement payload)
    {
        if (IsNullOrEmptyPayload(payload)) return;

        string? localPath = payload.TryGetProperty("filePath", out var p) ? p.GetString() : null;

        if (string.IsNullOrEmpty(localPath))
        {
            localPath = await ChooseFileAsync(
                "Сохранить книгу",
                [("Электронные книги FB2", ["fb2", "fb2.zip"])],
                "save"
            ).ConfigureAwait(false);

            if (string.IsNullOrEmpty(localPath))
            {
                Emit("cancel-loading");
                return;
            }
        }

        Emit("start-saving", Path.GetFileName(localPath));
        await fileService.SaveFileAsync(payload, localPath).ConfigureAwait(false);
        UpdateWindowTitle(localPath);
        Emit("save-success", localPath);
    }

    /// <summary>
    /// Обрабатывает команду "export-epub" — запрос на экспорт в EPUB текущего документа.
    /// Если путь не указан, открывается диалог выбора места сохранения.
    /// Выполняет сохранение через <see cref="FileService"/> и уведомляет об успехе.
    /// </summary>
    /// <param name="payload">JSON-элемент с данными для сохранения, включая содержимое и опциональный путь.</param>
    private async Task HandleEpubExport(JsonElement payload)
    {
        if (IsNullOrEmptyPayload(payload)) return;

        string? localPath = await ChooseFileAsync(
            "Экспорт в EPUB",
            [("Книги EPUB", ["epub"])],
            "save"
        ).ConfigureAwait(false);

        if (string.IsNullOrEmpty(localPath))
        {
            Emit("cancel-loading");
            return;
        }

        Emit("start-exporting", Path.GetFileName(localPath));
        await fileService.ExportEpubAsync(payload, localPath).ConfigureAwait(false);
        Emit("cancel-loading");
    }

    /// <summary>
    /// Обрабатывает команду "select-image" — запрос на вставку изображения.
    /// Открывает диалог выбора файла изображения, преобразует его в Data URL и отправляет результат во frontend.
    /// Поддерживает указание типа отображения (block/inline).
    /// </summary>
    /// <param name="payload">JSON-элемент с параметрами вставки изображения (например, тип отображения).</param>
    private async Task HandleSelectImage(JsonElement payload)
    {
        if (IsNullOrEmptyPayload(payload)) return;

        string displayType = payload.TryGetProperty("type", out var t) == true
            ? t.GetString() ?? "block"
            : "block";

        string? path = await ChooseFileAsync(
            "Выберите изображение",
            [("Изображения", ["jpg", "jpeg", "png"])],
            "open"
        ).ConfigureAwait(false);

        if (string.IsNullOrEmpty(path))
        {
            Emit("cancel-loading");
            return;
        }

        string data = await FileService.SelectImageAsync(path).ConfigureAwait(false); ;
        var info = new ImageInfoMessage(data, displayType, $"#{Guid.NewGuid()}");
        Emit("image-selected", info);
    }

    /// <summary>
    /// Обрабатывает команду "close-app" — запрос на закрытие приложения.
    /// </summary>
    private void HandleCloseApp()
    {
        CanClose = true;
        window.Close();
    }

    /// <summary>
    /// Обновляет заголовок главного окна приложения, отображая имя текущего файла.
    /// Вызывается после открытия или сохранения документа.
    /// </summary>
    /// <param name="path">Полный путь к файлу, из которого извлекается имя.</param>
    private static void UpdateWindowTitle(string path) => Program.UpdateWindowTitle(path);

    /// <summary>
    /// Асинхронно открывает нативный диалог выбора файла с заданным заголовком и фильтрами.
    /// Запоминает последний использованный путь для улучшения пользовательского опыта.
    /// </summary>
    /// <param name="title">Заголовок окна диалога выбора файла.</param>
    /// <param name="filters">Массив кортежей, определяющих фильтры файлов (например, "Изображения", ["jpg", "png"]).</param>
    /// <param name="dialogType">Тип диалога: "open" или "save"</param>
    /// <returns>Полный путь к выбранному файлу или <see langword="null"/>, если выбор отменён.</returns>
    private async Task<string?> ChooseFileAsync(string title, (string Name, string[] Extensions)[] filters, string dialogType)
    {
        if (dialogType == "save")
        {
            return await HandleSaveDialog(title, filters).ConfigureAwait(false);
        }

        return await HandleOpenDialog(title, filters).ConfigureAwait(false);
    }

    /// <summary>
    /// Асинхронно отображает диалог сохранения файла, обрабатывает результат и корректирует расширение.
    /// </summary>
    /// <param name="title">Заголовок окна диалога.</param>
    /// <param name="filters">Массив разрешённых расширений файлов.</param>
    /// <returns>Полный путь к выбранному файлу или <see langword="null"/>, если диалог отменён.</returns>
    private async Task<string?> HandleSaveDialog(string title, (string Name, string[] Extensions)[] filters)
    {
        string? localPath = await window.ShowSaveFileAsync(
            title: title, defaultPath: _lastUsedPath, filters: filters
        ).ConfigureAwait(false);

        if (string.IsNullOrEmpty(localPath)) return null;

        localPath = FixExtension(localPath, filters);
        UpdateLastUsedPath(localPath);
        return localPath;
    }

    /// <summary>
    /// Асинхронно отображает диалог открытия файла и обновляет историю директорий.
    /// </summary>
    /// <param name="title">Заголовок окна диалога.</param>
    /// <param name="filters">Массив разрешённых расширений файлов.</param>
    /// <returns>Полный путь к выбранному файлу или <see langword="null"/>, если диалог отменён.</returns>
    private async Task<string?> HandleOpenDialog(string title, (string Name, string[] Extensions)[] filters)
    {
        string[] result = await window.ShowOpenFileAsync(
            title: title, defaultPath: _lastUsedPath, multiSelect: false, filters: filters
        ).ConfigureAwait(false);

        string? localPath = result?.FirstOrDefault();
        if (!string.IsNullOrEmpty(localPath))
        {
            UpdateLastUsedPath(localPath);
        }

        return localPath;
    }

    /// <summary>
    /// Проверяет расширение файла на соответствие разрешённым фильтрам.
    /// Если расширение отсутствует или не входит в список допустимых, оно заменяется на первое из списка.
    /// </summary>
    /// <param name="localPath">Исходный путь к файлу.</param>
    /// <param name="filters">Массив разрешённых расширений файлов.</param>
    /// <returns>Путь с гарантированно валидным расширением.</returns>
    private static string FixExtension(string localPath, (string Name, string[] Extensions)[] filters)
    {
        var validExtensions = filters
            .SelectMany(f => f.Extensions)
            .Select(ext => ext.StartsWith('.') ? ext : "." + ext)
            .OrderByDescending(ext => ext.Length)
            .ToList();

        if (validExtensions.Any(ext => localPath.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            return localPath;

        string currentExt = Path.GetExtension(localPath);
        if (!string.IsNullOrWhiteSpace(currentExt) && currentExt.Length > 1)
        {
            localPath = localPath[..^currentExt.Length];
        }

        localPath = localPath.TrimEnd('.');

        if (validExtensions.Count > 0)
        {
            localPath += validExtensions[^1];
        }

        return localPath;
    }

    /// <summary>
    /// Сохраняет директорию выбранного файла в кэше <see cref="_lastUsedPath"/> для использования
    /// в качестве начальной директории при следующем открытии диалога.
    /// </summary>
    /// <param name="path">Полный путь к файлу.</param>
    private void UpdateLastUsedPath(string path)
    {
        try
        {
            _lastUsedPath = Path.GetDirectoryName(path);
        }
        catch
        {
            // Защита на случай некорректных путей ОС
        }
    }

    /// <summary>
    /// Проверяет, является ли <see cref="JsonElement"/> пустым (null или undefined).
    /// </summary>
    private static bool IsNullOrEmptyPayload(JsonElement payload) =>
        payload.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;

    /// <summary>
    /// Вспомогательный метод для формирования и отправки JSON-сообщения через событие <see cref="OnMessageEmitted"/>.
    /// </summary>
    /// <param name="type">Тип сообщения (например, "fb2-content", "error", "start-loading").</param>
    /// <param name="payload">Полезная нагрузка сообщения в виде строки (может быть JSON).</param>
    public void Emit(string type, object? payload = null)
    {
        var messageData = new EmitMessage(type, payload);

        // Используем перегрузку с TypeInfo
        var message = JsonSerializer.Serialize(messageData, EmitContext.Custom.EmitMessage);
        window.SendWebMessage(message);
    }
}
