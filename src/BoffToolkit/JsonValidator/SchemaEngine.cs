using System;
using System.Collections.Concurrent;
using System.Text.Json;
using Json.Schema;
using Json.Schema.Keywords;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BoffToolkit.JsonValidator {
    /// <summary>
    /// The JSON Schema engine behind <see cref="SchemaValidator"/>: JsonSchema.Net (MIT, kept below 9.0.0, whose binaries
    /// carry a maintenance-fee EULA), set up to give the verdicts that Newtonsoft.Json.Schema gave up to Boff.Toolkit 1.8.x.
    /// </summary>
    /// <remarks>
    /// What keeps the verdicts the same:
    /// <list type="bullet">
    /// <item>schema and document are read by Newtonsoft.Json, as before, so the same texts are accepted (comments, single
    /// quotes, a repeated property where the last one wins) and a date string is seen in the form Newtonsoft.Json gives it;</item>
    /// <item>a schema that declares draft-06, draft-07 (<c>http</c>, with or without the final <c>#</c>) or 2019-09 is read in
    /// that draft; any other schema (no <c>$schema</c>, the <c>https</c> id of draft-07, draft-04, an id of one's own) is read
    /// with the keywords of draft-07 and of 2019-09, the keywords next to <c>$ref</c> still apply, and a <c>pattern</c> that
    /// does not compile fails only on a string, as it did;</item>
    /// <item>the formats are always checked, with the rules of Newtonsoft.Json.Schema (see <see cref="CompatibleFormats"/>).</item>
    /// </list>
    /// Known differences, outside what RedCrab uses: a document that begins with a comment was accepted without being validated
    /// and is now validated (and refused, as it holds no value); a negative <c>minLength</c> or <c>maxLength</c> makes the schema
    /// invalid; <c>email</c> follows JsonSchema.Net, which refuses some addresses that were accepted (<c>a@b</c>, a one-letter
    /// top-level domain, non-ASCII local parts).
    /// Everything stays private to this class: the global registries of JsonSchema.Net are not touched, so an application
    /// that uses JsonSchema.Net itself is not affected. There is no quota: nothing counts the validations.
    /// </remarks>
    internal static class SchemaEngine {
        private const int MaxCachedSchemas = 256;

        private static readonly ConcurrentDictionary<string, JsonSchema> Cache = new(StringComparer.Ordinal);
        private static readonly object BuildLock = new();

        // The drafts that Newtonsoft.Json.Schema recognised and JsonSchema.Net knows. Newtonsoft compared the ids as Uri values,
        // which ignore the fragment: "http://json-schema.org/draft-07/schema" was draft-07 too.
        private static readonly (Uri Id, Dialect Dialect)[] KnownDialects = [
            (new Uri("http://json-schema.org/draft-06/schema#"), Dialect.Draft06),
            (new Uri("http://json-schema.org/draft-07/schema#"), Dialect.Draft07),
            (new Uri("https://json-schema.org/draft/2019-09/schema"), Dialect.Draft201909),
        ];

        /// <summary>
        /// The dialect of a schema without a recognised <c>$schema</c>: the keywords of draft-07 and those of 2019-09 that
        /// Newtonsoft.Json.Schema also applied to such a schema, with the keywords next to <c>$ref</c> applied as it applied them.
        /// </summary>
        private static readonly Dialect Undeclared = new(new IKeywordHandler[] {
            Json.Schema.Keywords.Draft06.AdditionalItemsKeyword.Instance,
            AdditionalPropertiesKeyword.Instance,
            AllOfKeyword.Instance,
            AnyOfKeyword.Instance,
            CommentKeyword.Instance,
            ConstKeyword.Instance,
            Json.Schema.Keywords.Draft06.ContainsKeyword.Instance,
            ContentEncodingKeyword.Instance,
            ContentMediaTypeKeyword.Instance,
            DefaultKeyword.Instance,
            Json.Schema.Keywords.Draft06.DefinitionsKeyword.Instance,
            Json.Schema.Keywords.Draft06.DependenciesKeyword.Instance,
            DescriptionKeyword.Instance,
            ElseKeyword.Instance,
            EnumKeyword.Instance,
            ExamplesKeyword.Instance,
            ExclusiveMaximumKeyword.Instance,
            ExclusiveMinimumKeyword.Instance,
            Json.Schema.Keywords.Draft06.FormatKeyword.Validate,
            Json.Schema.Keywords.Draft06.IdKeyword.Instance,
            IfKeyword.Instance,
            Json.Schema.Keywords.Draft06.ItemsKeyword.Instance,
            MaximumKeyword.Instance,
            MaxItemsKeyword.Instance,
            MaxLengthKeyword.Instance,
            MaxPropertiesKeyword.Instance,
            MinimumKeyword.Instance,
            MinItemsKeyword.Instance,
            MinLengthKeyword.Instance,
            MinPropertiesKeyword.Instance,
            MultipleOfKeyword.Instance,
            NotKeyword.Instance,
            OneOfKeyword.Instance,
            LenientPatternKeyword.Instance,
            PatternPropertiesKeyword.Instance,
            PropertiesKeyword.Instance,
            PropertyNamesKeyword.Instance,
            ReadOnlyKeyword.Instance,
            RefKeyword.Instance,
            RequiredKeyword.Instance,
            SchemaKeyword.Instance,
            ThenKeyword.Instance,
            TitleKeyword.Instance,
            TypeKeyword.Instance,
            UniqueItemsKeyword.Instance,
            WriteOnlyKeyword.Instance,
            DefsKeyword.Instance,
            Json.Schema.Keywords.Draft201909.AnchorKeyword.Instance,
            DependentRequiredKeyword.Instance,
            DependentSchemasKeyword.Instance,
            UnevaluatedPropertiesKeyword.Instance,
            Json.Schema.Keywords.Draft201909.UnevaluatedItemsKeyword.Instance,
        }) {
            Id = new Uri("https://boff.toolkit/json-validator/draft-07"),
            RefIgnoresSiblingKeywords = false,
            AllowUnknownKeywords = true,
        };

        // JToken.Parse keeps the comments of the text, and writes them back.
        private static readonly JsonDocumentOptions InstanceText = new() { CommentHandling = JsonCommentHandling.Skip };

        private static readonly EvaluationOptions Evaluation = new() {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true,
            FormatRegistry = CompatibleFormats.Registry,
        };

        /// <summary>
        /// The schema built from its text, from the cache when the same text was built before.
        /// </summary>
        /// <param name="schemaText">The text of the schema.</param>
        /// <returns>The built schema.</returns>
        /// <exception cref="Newtonsoft.Json.JsonReaderException">The text is not JSON.</exception>
        /// <exception cref="JsonSchemaException">The text is not a schema.</exception>
        internal static JsonSchema GetSchema(string schemaText) {
            if (schemaText is null) {
                throw new ArgumentNullException(nameof(schemaText));
            }
            if (Cache.TryGetValue(schemaText, out var cached)) {
                return cached;
            }
            lock (BuildLock) {
                if (Cache.TryGetValue(schemaText, out cached)) {
                    return cached;
                }
                var built = Build(schemaText);
                if (Cache.Count >= MaxCachedSchemas) {
                    Cache.Clear();
                }
                Cache[schemaText] = built;
                return built;
            }
        }

        /// <summary>
        /// Evaluates a JSON text against a built schema.
        /// </summary>
        /// <param name="schema">The built schema.</param>
        /// <param name="jsonContent">The JSON text.</param>
        /// <returns>The verdict, with one message for each failed keyword.</returns>
        /// <exception cref="Newtonsoft.Json.JsonReaderException">The text is not JSON.</exception>
        internal static ValidationResult Evaluate(JsonSchema schema, string jsonContent) {
            // JToken.Parse with its defaults, as 1.8.x did: a date string becomes a date, and is written back in the ISO
            // form that Newtonsoft.Json.Schema validated.
            var token = JToken.Parse(jsonContent);
            using var document = JsonDocument.Parse(token.ToString(Formatting.None), InstanceText);
            var results = schema.Evaluate(document.RootElement, Evaluation);
            if (results.IsValid) {
                return new ValidationResult(true, new List<string>());
            }
            var messages = new List<string>();
            Collect(results, messages);
            if (messages.Count == 0) {
                messages.Add("#: the value does not match the schema.");
            }
            return new ValidationResult(false, messages);
        }

        private static JsonSchema Build(string schemaText) {
            // Read as JSchema.Parse read it: Newtonsoft.Json, dates kept as text.
            using var reader = new JsonTextReader(new StringReader(schemaText)) { DateParseHandling = DateParseHandling.None };
            var token = JToken.ReadFrom(reader);
            reader.Read(); // as JSchema.Parse did: text after the schema, other than a comment, is refused here
            // A recognised draft is applied as such; any other $schema (the https id of draft-07 that RedCrab writes, draft-04,
            // an id of one's own) was ignored by Newtonsoft.Json.Schema, and is removed here, so that JsonSchema.Net does not
            // look for it.
            var dialect = Undeclared;
            if (token is JObject root && root["$schema"] is JValue { Type: JTokenType.String } declared) {
                if (Uri.TryCreate((string)declared!, UriKind.Absolute, out var id)) {
                    dialect = KnownDialects.FirstOrDefault(k => k.Id.Equals(id)).Dialect ?? Undeclared;
                }
                root.Remove("$schema");
            }
            var options = new BuildOptions {
                Dialect = dialect,
                SchemaRegistry = new SchemaRegistry(),
                DialectRegistry = new DialectRegistry(),
            };
            return JsonSchema.FromText(token.ToString(Formatting.None), options);
        }

        private static void Collect(EvaluationResults results, List<string> messages) {
            if (results.Errors != null) {
                var location = results.InstanceLocation.ToString();
                foreach (var error in results.Errors) {
                    messages.Add($"#{location}: {error.Key}: {error.Value}");
                }
            }
            if (results.Details != null) {
                foreach (var detail in results.Details) {
                    Collect(detail, messages);
                }
            }
        }
    }
}
