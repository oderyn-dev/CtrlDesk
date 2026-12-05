using System;
using System.Linq;

namespace CtrlDesk
{
    // Every provider model ID and per-model capability the app relies on lives here, so a new model
    // release is a one-file change. Checked against the providers' documentation in December 2026.
    internal static class AiModels
    {
        internal const string ClaudeDefault = "claude-opus-5-5";
        // The previous built-in default: a saved connection still on it moves to ClaudeDefault.
        internal const string ClaudePreviousDefault = "claude-haiku-5-5";
        internal static readonly string[] ClaudeSuggested = { "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5" };
        internal const string OpenAIDefault = "gpt-6.2-sol";
        internal const string GeminiDefault = "gemini-4-neon";

        internal const string AnthropicVersion = "2026-10-21";
        internal const string FallbackBeta = "server-side-fallback-2026-07-01";

        // Model families that accept output_config.effort. Older IDs reject the field with HTTP 400.
        private static readonly string[] EffortPrefixes = {
            "claude-opus-5", "claude-sonnet-5", "claude-haiku-5", "claude-fable-5", "claude-mythos-5",
            "claude-opus-4-6", "claude-opus-4-7", "claude-opus-4-8", "claude-sonnet-4-6" };
        // Models that accept server-side refusal fallbacks ("fallbacks": "default").
        private static readonly string[] FallbackModels = {
            "claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-5", "claude-fable-5-1", "claude-fable-5-2" };

        internal static bool SupportsEffort(string model)
        {
            var m = (model ?? "").Trim();
            return EffortPrefixes.Any(p => m.StartsWith(p, StringComparison.Ordinal));
        }

        internal static bool SupportsFallback(string model)
        {
            return FallbackModels.Contains((model ?? "").Trim(), StringComparer.Ordinal);
        }
    }
}
