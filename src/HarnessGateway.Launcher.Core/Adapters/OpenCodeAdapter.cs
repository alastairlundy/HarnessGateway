using System.Text.Json;
using CliInvoke;
using HarnessGateway.Launcher.Core.Adapters.Helpers;
using HarnessGateway.Launcher.Core.Launch;
using HarnessGateway.Launcher.Core.Serialization;

namespace HarnessGateway.Launcher.Core.Adapters;

public sealed class OpenCodeAdapter : IHarnessAdapter, INonInteractiveLaunchAdapter
{
    public HarnessMetadata Metadata { get; } = new(
        Name: "OpenCode",
        CommandName: "opencode",
        [],
        Kind: HarnessKind.Cli,
        RequiresModel: true,
        InstallHint: "Install via: npm install -g @opencode/cli",
        DetectionCommand: "opencode --version",
        ["opencode.json"],
        new HashSet<ProtocolKind>
        {
            ProtocolKind.OpenAiChat,
            ProtocolKind.OpenAiResponses,
            ProtocolKind.Anthropic,
        },
        new HashSet<ConfigurationSurface>(),
        []);

    private readonly Func<string, CancellationToken, Task<AvailabilityResult>> _detectCommand;

    public OpenCodeAdapter()
        : this(DetectOnPath)
    {
    }

    internal OpenCodeAdapter(Func<string, CancellationToken, Task<AvailabilityResult>> detectCommand)
    {
        _detectCommand = detectCommand;
    }

    public Task<AvailabilityResult> IsAvailableAsync(CancellationToken cancellationToken = default) =>
        _detectCommand("opencode", cancellationToken);

    public Task<LaunchPlan> PlanLaunchAsync(ResolvedLaunch request, CancellationToken cancellationToken = default) =>
        Task.FromResult(BuildPlan(request, printPrompt: null));

    /// <summary>
    /// The one-shot mode: <c>opencode run "&lt;message&gt;"</c> - the
    /// harness's own subcommand for a single message. Configuration plans
    /// exactly as the interactive launch does (the inline-config env var
    /// carries the provider and model for both modes).
    /// </summary>
    public Task<LaunchPlan> PlanNonInteractiveAsync(
        ResolvedLaunch request,
        string prompt,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BuildPlan(request, prompt));

    private static LaunchPlan BuildPlan(ResolvedLaunch request, string? printPrompt)
    {
        (ProtocolEmission emission, string? model) = ResolveEmission(request);

        // The AI SDK behind opencode posts Responses-API requests to
        // {baseURL}/responses itself, so an endpoint that already ends in
        // the segment would be doubled. Adapter-owned and protocol-gated:
        // the chat and anthropic launch paths keep the endpoint exactly as
        // configured.
        emission = EmissionMerge.DropResponsesSegment(emission);

        // One shared mapping: the emission carries this protocol's
        // env-var names and values, merged by the one consumption rule.
        Dictionary<string, string?> envVars = new(StringComparer.Ordinal);
        EmissionMerge.MergeInto(envVars, emission, request.ApiKey);

        string? providerId = emission.Protocol switch
        {
            ProtocolKind.OpenAiChat or ProtocolKind.OpenAiResponses => "openai",
            ProtocolKind.Anthropic => "anthropic",
            _ => null,
        };

        // opencode v2 has no top-level --model flag: `opencode --model <id>`
        // is rejected outright ("Unrecognized flag: --model", exit 1), so the
        // model cannot go on argv for the TUI launch. It reaches the
        // session through the inline-config env var instead, which opencode
        // loads between global and project configuration and which never
        // touches a file on disk. Provider options use {env:...} references
        // rather than literals - the key never gets duplicated into a second
        // channel, and the TUI prompts for auth when no key is set. `opencode
        // run` reads the same configuration, and the one-shot plan sets the
        // same variable.
        if (providerId is not null && model is { Length: > 0 })
        {
            string configContent = BuildSessionConfig(providerId, emission.BaseUrlValue, model);
            envVars["OPENCODE_CONFIG_CONTENT"] = configContent;
        }

        ProcessConfiguration config = new("opencode")
        {
            Arguments = "",
            WorkingDirectoryPath = request.WorkingDirectory,
            OutputRedirection = true,
            EnvironmentVariables = envVars,
            // `opencode run [message...]` is the one-shot subcommand; the
            // message goes into ArgumentList so it stays one argv element. When
            // ArgumentList is non-empty the process library ignores the
            // Arguments string - which is exactly what `run` wants. An empty
            // list (the interactive launch) is the property's default.
            ArgumentList = BuildArguments(printPrompt, request.ReasoningLevel),
        };

        return new LaunchPlan(config, []);
    }

    /// <summary>
    /// The argv for either mode: the root/TUI command keeps --standalone
    /// only, while <c>opencode run</c> also takes the prompt and --variant.
    /// The variant is a run-command flag - the root command has no launch-
    /// time slot for it - and the model string is never fused with one.
    /// </summary>
    private static List<string> BuildArguments(string? printPrompt, string? reasoningLevel)
    {
        List<string> args = printPrompt is null
            ? ["--standalone"]
            : ["run", "--standalone", printPrompt];
        if (printPrompt is not null && reasoningLevel is { Length: > 0 })
        {
            args.Add("--variant");
            args.Add(reasoningLevel);
        }

        return args;
    }

    /// <summary>
    /// Direct case branching: each case hands over its own effective
    /// protocol, base URL, and model - no stored-looking provider is
    /// synthesized in between, and no protocol is computed here.
    /// </summary>
    private static (ProtocolEmission Emission, string? Model) ResolveEmission(ResolvedLaunch request) =>
        request.Launch switch
        {
            LaunchResolution.ProviderCase providerCase => (
                request.EmissionPlanner.Plan(providerCase.Protocol, providerCase.BaseUri),
                providerCase.Model),
            LaunchResolution.AdHocCase adHoc => (
                request.EmissionPlanner.Plan(adHoc.Protocol, adHoc.BaseUri),
                adHoc.Model),
            _ => throw new InvalidOperationException(
                $"unexpected launch resolution case '{request.Launch.GetType().Name}'"),
        };

    /// <summary>
    /// Builds the inline session config (OPENCODE_CONFIG_CONTENT): the model
    /// selection plus the provider entry that carries the per-launch endpoint
    /// override and registers the model id, since custom gateway endpoints
    /// are not in opencode's bundled model registry. String values are
    /// escaped with the runtime JSON encoder; nothing else in the payload is
    /// caller-controlled, so composition stays a fixed shape.
    /// </summary>
    private static string BuildSessionConfig(string providerId, string baseUrl, string model)
    {
        string apiKeyRef = string.Equals(providerId, "openai", StringComparison.OrdinalIgnoreCase)
            ? "{env:OPENAI_API_KEY}"
            : "{env:ANTHROPIC_API_KEY}";

        string providerJson = JsonSerializer.Serialize(providerId, StringJsonContext.Default.String);
        string baseUrlJson = JsonSerializer.Serialize(baseUrl, StringJsonContext.Default.String);
        string apiKeyJson = JsonSerializer.Serialize(apiKeyRef, StringJsonContext.Default.String);
        string modelIdJson = JsonSerializer.Serialize($"{providerId}/{model}", StringJsonContext.Default.String);
        string modelJson = JsonSerializer.Serialize(model, StringJsonContext.Default.String);

        // Plain concatenation: a raw interpolated string literal fights the
        // payload's literal brace pairs ({"name":...}}), and every controlled
        // value is already escaped above.
        return "{\"$schema\":\"https://opencode.ai/config.json\",\"model\":" + modelIdJson
                                                                             + ",\"provider\":{" + providerJson
                                                                             + ":{\"options\":{\"baseURL\":" + baseUrlJson
                                                                             + ",\"apiKey\":" + apiKeyJson
                                                                             + "},\"models\":{" + modelJson
                                                                             + ":{\"name\":" + modelJson + "}}}}}";
    }

    internal static async Task<AvailabilityResult> DetectOnPath(string command, CancellationToken cancellationToken)
    {
        try
        {
            string fileName = OperatingSystem.IsWindows() ? "where" : "which";
            ProcessConfiguration config = new (fileName, command)
            {
                OutputRedirection = true,
            };

            ProcessResult result = await CliRun.RunAsync(config, cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? AvailabilityResult.Found : AvailabilityResult.Absent;
        }
        catch (Exception ex)
        {
            // A probe that could not run has established nothing: report
            // no answer, carrying why, rather than a negative that was
            // never measured.
            return AvailabilityResult.Unknown($"{ex.GetType().Name}: {ex.Message}");
        }
    }
}
