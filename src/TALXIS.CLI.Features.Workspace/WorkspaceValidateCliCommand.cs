using System.ComponentModel;
using DotMake.CommandLine;
using Microsoft.Extensions.Logging;
using TALXIS.CLI.Core;
using TALXIS.CLI.Logging;
using TALXIS.Platform.Metadata.Validation;

namespace TALXIS.CLI.Features.Workspace;

[CliReadOnly]
[CliCommand(
    Name = "validate",
    Description = "Validates solution workspace files against XSD schemas, checks for structural issues, and loads the metadata model. Skips well-known throwaway directories (node_modules, bin, obj, ...), files under any Node/TS project (anything next to a package.json), and honors the workspace .gitignore by default.")]
public sealed class WorkspaceValidateCliCommand : TxcLeafCommand
{
    protected override ILogger Logger { get; } = TxcLoggerFactory.CreateLogger(nameof(WorkspaceValidateCliCommand));

    [CliArgument(Description = "Path to the solution project directory to validate.")]
    public string Path { get; set; } = ".";

    [CliOption(Name = "--file", Required = false, Description = "Validate a single file (relative path within the workspace).")]
    public string? File { get; set; }

    [CliOption(Name = "--no-ignore", Required = false, Description = "Disable default ignore rules and skip reading .gitignore. Every file under the workspace will be validated, including node_modules and build output.")]
    [DefaultValue(false)]
    public bool NoIgnore { get; set; }

    [CliOption(Name = "--no-gitignore", Required = false, Description = "Apply built-in defaults (node_modules, bin, obj, ...) but ignore the workspace .gitignore.")]
    [DefaultValue(false)]
    public bool NoGitignore { get; set; }

    protected override async Task<int> ExecuteAsync()
    {
        var fullPath = System.IO.Path.GetFullPath(Path);
        if (!Directory.Exists(fullPath))
        {
            Logger.LogError("Directory not found: {Path}", fullPath);
            return ExitError;
        }

        IReadOnlyList<ValidationResult> results;

        if (File != null)
        {
            // Single file validation
            var filePath = System.IO.Path.Combine(fullPath, File);
            if (!System.IO.File.Exists(filePath))
            {
                Logger.LogError("File not found: {File}", filePath);
                return ExitError;
            }
            var schemaValidator = new SchemaValidator();
            results = schemaValidator.ValidateFile(filePath);
        }
        else
        {
            // Full workspace validation
            var validator = new WorkspaceValidator();
            var report = validator.ValidateDirectory(fullPath);

            var allResults = report.Results;
            results = ApplyIgnoreFilter(fullPath, allResults);

            int skipped = allResults.Count - results.Count;
            if (skipped > 0)
                Logger.LogInformation("Skipped {Skipped} result(s) from ignored paths.", skipped);

            // Show component summary if model loaded
            if (report.LoadedComponents != null)
            {
                Logger.LogInformation("Components: {Summary}", report.LoadedComponents.ToString());
            }
        }

        int errors = 0;
        int warnings = 0;
        foreach (var result in results)
        {
            var file = result.FilePath != null
                ? System.IO.Path.GetRelativePath(fullPath, result.FilePath)
                : "unknown";
            var location = result.Line.HasValue ? $"({result.Line},{result.Column ?? 0})" : "";

            if (result.Severity == ValidationSeverity.Error)
            {
                Logger.LogError("{File}{Location}: {Code} {Message}", file, location, result.Code, result.Message);
                errors++;
            }
            else
            {
                Logger.LogWarning("{File}{Location}: {Code} {Message}", file, location, result.Code, result.Message);
                warnings++;
            }
        }

        if (errors == 0 && warnings == 0)
        {
            OutputFormatter.WriteResult("succeeded", $"Validation passed");
            return ExitSuccess;
        }

        OutputFormatter.WriteResult(errors > 0 ? "failed" : "succeeded",
            $"Validation complete: {errors} error(s), {warnings} warning(s)");
        return errors > 0 ? ExitError : ExitSuccess;
    }

    private IReadOnlyList<ValidationResult> ApplyIgnoreFilter(
        string workspaceRoot, IReadOnlyList<ValidationResult> all)
    {
        if (NoIgnore)
            return all;

        var filter = new WorkspaceFileFilter(workspaceRoot, applyDefaults: true, readGitignore: !NoGitignore);
        var filtered = new List<ValidationResult>(all.Count);
        foreach (var result in all)
        {
            if (result.FilePath is not null && filter.IsIgnored(result.FilePath))
                continue;
            filtered.Add(result);
        }
        return filtered;
    }
}
