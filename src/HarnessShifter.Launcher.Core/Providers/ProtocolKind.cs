using System.Text.Json.Serialization;

namespace HarnessShifter.Launcher.Core.Providers;

public enum ProtocolKind
{
    [JsonPropertyName("openai-chat")]
    OpenAiChat,

    [JsonPropertyName("openai-responses")]
    OpenAiResponses,

    [JsonPropertyName("anthropic")]
    Anthropic,
}
