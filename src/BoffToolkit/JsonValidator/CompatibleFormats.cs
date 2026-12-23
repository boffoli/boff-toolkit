using System;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Json.Schema;

namespace BoffToolkit.JsonValidator {
    /// <summary>
    /// The formats checked by <see cref="SchemaEngine"/>, with the verdicts that Newtonsoft.Json.Schema gave up to
    /// Boff.Toolkit 1.8.x.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><c>date-time</c> and <c>time</c>: the offset is optional (<c>2026-12-23T10:00:00</c> passes), <c>T</c> and <c>Z</c>
    /// may be lower case, the seconds are required, the fraction has any number of digits; the date must exist;</item>
    /// <item><c>date</c>, <c>uuid</c>, <c>uri</c>, <c>regex</c>, <c>utc-millisec</c>, <c>hostname</c> (and <c>host-name</c>),
    /// <c>ipv4</c> (and <c>ip-address</c>): the same .NET checks as before;</item>
    /// <item><c>email</c>, <c>ipv6</c>, <c>uri-reference</c>, <c>uri-template</c>, <c>json-pointer</c>, <c>duration</c>: the
    /// checks of JsonSchema.Net;</item>
    /// <item><c>idn-email</c>, <c>idn-hostname</c>, <c>iri</c>, <c>iri-reference</c>, <c>relative-json-pointer</c>, and any other
    /// format: not checked, as before;</item>
    /// <item><c>color</c>: a CSS 2.1 colour keyword, <c>#rgb</c> or <c>#rrggbb</c>, as before.</item>
    /// </list>
    /// A format applies to strings only.
    /// </remarks>
    internal static class CompatibleFormats {
        private static readonly Regex Hostname = new(
            "^(?=.{1,255}$)[0-9A-Za-z](?:[0-9A-Za-z-]{0,61}[0-9A-Za-z])?(?:\\.[0-9A-Za-z](?:[0-9A-Za-z-]{0,61}[0-9A-Za-z])?)*\\.?$",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// The registry of the formats, private to the engine.
        /// </summary>
        internal static FormatRegistry Registry { get; } = Create();

        private static FormatRegistry Create() {
            var registry = new FormatRegistry();
            registry.Register(OnStrings("date-time", IsDateTime));
            registry.Register(OnStrings("time", value => IsTime(value, 0)));
            registry.Register(OnStrings("date", value =>
                DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)));
            registry.Register(OnStrings("uuid", value => Guid.TryParseExact(value, "D", out _)));
            registry.Register(OnStrings("uri", value => Uri.IsWellFormedUriString(value, UriKind.Absolute)));
            registry.Register(OnStrings("regex", IsRegex));
            registry.Register(OnStrings("utc-millisec", value =>
                double.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _)));
            registry.Register(OnStrings("hostname", value => Hostname.IsMatch(value)));
            registry.Register(OnStrings("host-name", value => Hostname.IsMatch(value)));
            registry.Register(OnStrings("ipv4", IsIpv4));
            registry.Register(OnStrings("ip-address", IsIpv4));
            registry.Register(OnStrings("color", IsColor));
            foreach (var unchecked_ in new[] { "idn-email", "idn-hostname", "iri", "iri-reference", "relative-json-pointer" }) {
                registry.Register(new PredicateFormat(unchecked_, _ => true));
            }
            return registry;
        }

        private static Format OnStrings(string name, Func<string, bool> rule) =>
            new PredicateFormat(name, element => element.ValueKind != JsonValueKind.String || rule(element.GetString()!));

        // The CSS 2.1 colour keywords, or #rgb, or #rrggbb.
        private static readonly HashSet<string> ColorNames = new(StringComparer.Ordinal) {
            "aqua", "black", "blue", "fuchsia", "gray", "green", "lime", "maroon", "navy", "olive", "orange", "purple", "red",
            "silver", "teal", "white", "yellow",
        };

        private static bool IsColor(string value) {
            if (ColorNames.Contains(value)) {
                return true;
            }
            return value.Length is 4 or 7 && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
        }

        private static bool IsRegex(string value) {
            try {
                _ = new Regex(value);
                return true;
            }
            catch (ArgumentException) {
                return false;
            }
        }

        private static bool IsIpv4(string value) {
            var parts = value.Split('.');
            if (parts.Length != 4) {
                return false;
            }
            foreach (var part in parts) {
                if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 0 || number > 255) {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// <c>yyyy-MM-dd</c>, then <c>T</c> or <c>t</c>, then a time as <see cref="IsTime"/> takes it.
        /// </summary>
        internal static bool IsDateTime(string value) {
            if (!Digits(value, 0, 4, out var year) || year < 1 || !At(value, 4, '-')
                || !Digits(value, 5, 2, out var month) || month < 1 || month > 12 || !At(value, 7, '-')
                || !Digits(value, 8, 2, out var day) || day < 1 || day > DateTime.DaysInMonth(year, month)) {
                return false;
            }
            return (At(value, 10, 'T') || At(value, 10, 't')) && IsTime(value, 11);
        }

        /// <summary>
        /// From <paramref name="start"/>: <c>HH:mm:ss</c> (24:00:00 allowed, with no fraction other than zeros), an optional
        /// fraction of 1 to 256 digits, then an optional offset.
        /// </summary>
        internal static bool IsTime(string value, int start) {
            if (!Digits(value, start, 2, out var hour) || !At(value, start + 2, ':')
                || !Digits(value, start + 3, 2, out var minute) || !At(value, start + 5, ':')
                || !Digits(value, start + 6, 2, out var second)
                || hour > 24 || minute > 59 || second > 59 || (hour == 24 && (minute != 0 || second != 0))) {
                return false;
            }
            var index = start + 8;
            if (At(value, index, '.')) {
                var first = ++index;
                var nonZero = false;
                while (index < value.Length && index - first < 256 && IsDigit(value[index])) {
                    nonZero |= value[index] != '0';
                    index++;
                }
                if (index == first || (hour == 24 && nonZero)) {
                    return false;
                }
            }
            return IsOffset(value, index);
        }

        /// <summary>
        /// The rest of the text, from <paramref name="index"/>: nothing; <c>Z</c> or <c>z</c>; a sign and two digits, then
        /// optionally a colon, two digits, or a colon and two digits. Without a sign, a colon or two digits are also taken,
        /// as Newtonsoft.Json.Schema took them.
        /// </summary>
        private static bool IsOffset(string value, int index) {
            if (index >= value.Length) {
                return true;
            }
            var sign = value[index];
            if (sign == 'Z' || sign == 'z') {
                return index + 1 == value.Length;
            }
            if ((sign == '+' || sign == '-') && index + 3 <= value.Length && Digits(value, index + 1, 2, out _)) {
                index += 3;
            }
            if (index < value.Length) {
                if (value[index] == ':') {
                    index++;
                    if (Digits(value, index, 2, out _)) {
                        index += 2;
                    }
                }
                else if (Digits(value, index, 2, out _)) {
                    index += 2;
                }
            }
            return index == value.Length;
        }

        private static bool At(string value, int index, char expected) => index < value.Length && value[index] == expected;

        private static bool IsDigit(char c) => c >= '0' && c <= '9';

        private static bool Digits(string value, int start, int count, out int number) {
            number = 0;
            if (start + count > value.Length) {
                return false;
            }
            for (var i = start; i < start + count; i++) {
                if (!IsDigit(value[i])) {
                    number = 0;
                    return false;
                }
                number = number * 10 + (value[i] - '0');
            }
            return true;
        }
    }
}
