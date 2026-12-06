using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

const string usage = "Usage: RoccoposClientBuilder --source <repo> --connection-string <value> --client-name <name> --logo <path> [--output <dir>] [--dry-run]";

try
{
    var options = BuildOptions.Parse(args);
    if (options.ShowHelp)
    {
        Console.WriteLine(usage);
        return 0;
    }

    options.Validate();
    var publisher = new ClientPublisher(options);
    var result = await publisher.RunAsync();
    Console.WriteLine($"Installer: {result.InstallerPath}");
    Console.WriteLine($"Information: {result.InformationPath}");
    Console.WriteLine($"SHA256: {result.Sha256}");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Build failed: {exception.Message}");
    return 1;
}

internal sealed class BuildOptions
{
    public string SourceRepository { get; private set; } = string.Empty;
    public string ConnectionString { get; private set; } = string.Empty;
    public string ClientName { get; private set; } = string.Empty;
    public string LogoPath { get; private set; } = string.Empty;
    public string? OutputDirectory { get; private set; }
    public bool DryRun { get; private set; }
    public bool ShowHelp { get; private set; }

    public static BuildOptions Parse(string[] args)
    {
        var options = new BuildOptions();
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            switch (argument.ToLowerInvariant())
            {
                case "--help":
                case "-h":
                    options.ShowHelp = true;
                    break;
                case "--dry-run":
                    options.DryRun = true;
                    break;
                case "--source":
                    options.SourceRepository = ReadValue(args, ref index, argument);
                    break;
                case "--connection-string":
                    options.ConnectionString = ReadValue(args, ref index, argument);
                    break;
                case "--client-name":
                    options.ClientName = ReadValue(args, ref index, argument);
                    break;
                case "--logo":
                    options.LogoPath = ReadValue(args, ref index, argument);
                    break;
                case "--output":
                    options.OutputDirectory = ReadValue(args, ref index, argument);
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{argument}'. Use --help for usage.");
            }
        }

        return options;
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(SourceRepository))
            throw new ArgumentException("--source is required.");
        if (string.IsNullOrWhiteSpace(ConnectionString))
            throw new ArgumentException("--connection-string is required.");
        if (string.IsNullOrWhiteSpace(ClientName))
            throw new ArgumentException("--client-name is required.");
        if (string.IsNullOrWhiteSpace(LogoPath))
            throw new ArgumentException("--logo is required.");

        SourceRepository = Path.GetFullPath(SourceRepository);
        LogoPath = Path.GetFullPath(LogoPath);
        if (!Directory.Exists(SourceRepository))
            throw new DirectoryNotFoundException($"Source repository was not found: {SourceRepository}");
        if (!File.Exists(LogoPath))
            throw new FileNotFoundException("Logo file was not found.", LogoPath);
        if (!File.Exists(Path.Combine(SourceRepository, "RaccoonWarehouse-master", "RaccoonWarehouse.csproj")))
            throw new FileNotFoundException("RaccoonWarehouse.csproj was not found under the source repository.");
        if (!File.Exists(Path.Combine(SourceRepository, "RaccoonWarehouse-master", "appsettings.json")))
            throw new FileNotFoundException("The source appsettings.json was not found.");
    }

    private static string ReadValue(string[] args, ref int index, string argument)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[++index]))
            throw new ArgumentException($"{argument} requires a value.");
        return args[index];
    }
}

internal sealed record PublishResult(string InstallerPath, string InformationPath, string Sha256);

internal sealed class ClientPublisher
{
    private readonly BuildOptions _options;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private static readonly byte[] PayloadMarker = Encoding.ASCII.GetBytes("ROCCOPOS_SETUP_PAYLOAD_V1");

    public ClientPublisher(BuildOptions options) => _options = options;

    public async Task<PublishResult> RunAsync()
    {
        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var safeClientName = MakeSafeFileName(_options.ClientName);
        var outputDirectory = Path.GetFullPath(_options.OutputDirectory ?? Path.Combine(_options.SourceRepository, "publish", "clients", safeClientName));
        var temporaryRoot = Path.Combine(Path.GetTempPath(), "RoccoposClientBuilder", Guid.NewGuid().ToString("N"));
        var publishDirectory = Path.Combine(temporaryRoot, "app");
        var setupPublishDirectory = Path.Combine(temporaryRoot, "setup");
        var payloadPath = Path.Combine(temporaryRoot, "payload.zip");
        var projectPath = Path.Combine(_options.SourceRepository, "RaccoonWarehouse-master", "RaccoonWarehouse.csproj");
        var sourceSettingsPath = Path.Combine(_options.SourceRepository, "RaccoonWarehouse-master", "appsettings.json");
        var setupProjectPath = Path.Combine(_options.SourceRepository, "tools", "RoccoposSetup", "RoccoposSetup.csproj");

        Console.WriteLine($"Client: {_options.ClientName}");
        Console.WriteLine($"Source: {_options.SourceRepository}");
        Console.WriteLine($"Output: {outputDirectory}");
        Console.WriteLine($"Database: {RedactConnectionString(_options.ConnectionString)}");

        if (_options.DryRun)
        {
            Console.WriteLine("Dry run: no publish, file copy, or database operation was performed.");
            return new(Path.Combine(outputDirectory, "The System Setup.exe"), Path.Combine(outputDirectory, "The System Setup-Ar-En.txt"), "dry-run");
        }

        try
        {
            Console.WriteLine("[1/8] Preparing temporary build workspace...");
            Directory.CreateDirectory(publishDirectory);
            Directory.CreateDirectory(setupPublishDirectory);

            Console.WriteLine("[2/8] Publishing the latest application build...");
            await RunProcessAsync(
                "dotnet",
                $"publish \"{projectPath}\" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o \"{publishDirectory}\"",
                _options.SourceRepository);

            Console.WriteLine("[3/8] Injecting the client database settings...");
            var settings = JsonNode.Parse(await File.ReadAllTextAsync(sourceSettingsPath)) as JsonObject
                ?? throw new InvalidDataException("The source appsettings.json is not a JSON object.");
            var connectionStrings = settings["ConnectionStrings"] as JsonObject
                ?? throw new InvalidDataException("appsettings.json does not contain ConnectionStrings.");
            connectionStrings["DefaultConnection"] = _options.ConnectionString;
            await File.WriteAllTextAsync(Path.Combine(publishDirectory, "appsettings.json"), settings.ToJsonString(_jsonOptions));

            Console.WriteLine("[4/8] Copying the client logo and assets...");
            var assetsDirectory = Path.Combine(publishDirectory, "Assets");
            Directory.CreateDirectory(assetsDirectory);
            File.Copy(_options.LogoPath, Path.Combine(assetsDirectory, "logo.jpg"), overwrite: true);

            Console.WriteLine("[5/8] Publishing the single-file setup bootstrapper...");
            await RunProcessAsync(
                "dotnet",
                $"publish \"{setupProjectPath}\" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o \"{setupPublishDirectory}\"",
                _options.SourceRepository);

            Console.WriteLine("[6/8] Embedding the application inside the setup executable...");
            Directory.CreateDirectory(outputDirectory);
            var setupTemplate = Path.Combine(setupPublishDirectory, "The System Setup.exe");
            if (!File.Exists(setupTemplate))
                throw new FileNotFoundException("Setup bootstrapper was not produced.", setupTemplate);
            ZipFile.CreateFromDirectory(publishDirectory, payloadPath, CompressionLevel.Fastest, includeBaseDirectory: false);

            var installerPath = Path.Combine(outputDirectory, "The System Setup.exe");
            var stagedInstallerPath = Path.Combine(temporaryRoot, "The System Setup.exe");
            File.Copy(setupTemplate, stagedInstallerPath, overwrite: true);
            await AppendPayloadAsync(stagedInstallerPath, payloadPath);

            Console.WriteLine("[7/8] Creating the client information file...");
            var informationPath = Path.Combine(outputDirectory, "The System Setup-Ar-En.txt");
            var stagedInformationPath = Path.Combine(temporaryRoot, "The System Setup-Ar-En.txt");
            var sha256 = await CalculateSha256Async(stagedInstallerPath);
            var information = $"""
                The System Setup
                =================

                Client / العميل: {_options.ClientName}
                Build date / تاريخ الإنشاء: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}
                Runtime: win-x64
                Configuration: Release
                Application: The System
                Installer SHA256: {sha256}
                Database: {RedactConnectionString(_options.ConnectionString)}
                Source repository: {_options.SourceRepository}

                This file documents the installer beside it.
                هذا الملف يوثق بيانات ملف التثبيت الموجود بجانبه.
                """;
            await File.WriteAllTextAsync(stagedInformationPath, information, Encoding.UTF8);

            Console.WriteLine("[8/8] Replacing the previous client delivery...");
            ReplacePreviousDelivery(outputDirectory, stagedInstallerPath, stagedInformationPath);
            Console.WriteLine("Final delivery contains only the new installer and information file.");
            Console.WriteLine("Completed successfully.");
            Console.WriteLine($"Installer: {installerPath}");
            Console.WriteLine($"Information: {informationPath}");
            Console.WriteLine($"SHA256: {sha256}");
            return new(installerPath, informationPath, sha256);
        }
        finally
        {
            if (Directory.Exists(temporaryRoot))
                Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    private static void ReplacePreviousDelivery(
        string outputDirectory,
        string stagedInstallerPath,
        string stagedInformationPath)
    {
        // The output directory is client-specific. Remove only names produced by
        // this builder or by its previous ZIP-based version; unrelated files are
        // deliberately preserved.
        var knownDeliveryFiles = new[]
        {
            "The System Setup.exe",
            "The System Setup-Ar-En.txt",
            "The System Setup.zip",
            "The System Setup Package.zip",
            "RoccoposClientBuilder.zip",
            "RaccoonWarehouse.zip",
            "BuildReport.json"
        };

        foreach (var fileName in knownDeliveryFiles)
        {
            var path = Path.Combine(outputDirectory, fileName);
            if (File.Exists(path))
                File.Delete(path);
        }

        File.Move(stagedInstallerPath, Path.Combine(outputDirectory, "The System Setup.exe"));
        File.Move(stagedInformationPath, Path.Combine(outputDirectory, "The System Setup-Ar-En.txt"));
    }

    private static async Task AppendPayloadAsync(string installerPath, string payloadPath)
    {
        await using var installer = new FileStream(installerPath, FileMode.Append, FileAccess.Write, FileShare.Read);
        await using var payload = File.OpenRead(payloadPath);
        await payload.CopyToAsync(installer);
        await installer.WriteAsync(BitConverter.GetBytes(payload.Length));
        await installer.WriteAsync(PayloadMarker);
    }

    private static async Task<string> CalculateSha256Async(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
    }

    private static async Task RunProcessAsync(string fileName, string arguments, string workingDirectory)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        process.Start();
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        var stopwatch = Stopwatch.StartNew();
        while (!process.HasExited)
        {
            Console.Write($"\r    Publishing... elapsed {stopwatch.Elapsed:hh\\:mm\\:ss}");
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        Console.WriteLine();
        await process.WaitForExitAsync();
        var output = await outputTask;
        var error = await errorTask;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"dotnet publish failed with exit code {process.ExitCode}: {error.Trim()}{Environment.NewLine}{output.Trim()}");
    }

    private static string MakeSafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Trim().Select(character => invalid.Contains(character) ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(safe) ? "Client" : safe;
    }

    private static string RedactConnectionString(string value)
    {
        var parts = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(';', parts.Select(part =>
        {
            var separator = part.IndexOf('=');
            if (separator < 0)
                return part;
            var key = part[..separator];
            return key.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                   key.Contains("pwd", StringComparison.OrdinalIgnoreCase)
                ? key + "=<redacted>"
                : part;
        }));
    }
}
