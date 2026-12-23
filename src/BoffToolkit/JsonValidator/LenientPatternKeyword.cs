using System;
using System.Text.Json;
using System.Text.RegularExpressions;
using Json.Schema;
using Json.Schema.Keywords;

namespace BoffToolkit.JsonValidator {
    /// <summary>
    /// <c>pattern</c>, with a regular expression that does not compile refused only when a string meets it, as
    /// Newtonsoft.Json.Schema did; JsonSchema.Net refuses the whole schema when it builds it.
    /// </summary>
    internal sealed class LenientPatternKeyword : PatternKeyword {
        /// <summary>
        /// The only instance.
        /// </summary>
        public new static LenientPatternKeyword Instance { get; } = new();

        private LenientPatternKeyword() {
        }

        /// <inheritdoc/>
        public override object? ValidateKeywordValue(JsonElement value) {
            try {
                return base.ValidateKeywordValue(value);
            }
            catch (ArgumentException ex) {
                return new Unusable(value.GetString()!, ex.Message);
            }
        }

        /// <inheritdoc/>
        public override KeywordEvaluation Evaluate(KeywordData keyword, EvaluationContext context) {
            if (keyword.Value is not Unusable unusable || context.Instance.ValueKind != JsonValueKind.String) {
                return base.Evaluate(keyword, context);
            }
            return new KeywordEvaluation {
                Keyword = Name,
                IsValid = false,
                Error = $"The pattern '{unusable.Pattern}' is not a valid regular expression: {unusable.Reason}",
            };
        }

        private sealed class Unusable(string pattern, string reason) {
            public string Pattern { get; } = pattern;

            public string Reason { get; } = reason;
        }
    }
}
