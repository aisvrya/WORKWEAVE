using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WorkWeave.API.Workflows.Engine;

public class ConditionEvaluator : IConditionEvaluator
{
    public bool Evaluate(string? conditionExpression, string? inputPayloadJson, string? contextDataJson = null)
    {
        if (string.IsNullOrWhiteSpace(conditionExpression))
        {
            return true;
        }

        using var inputDoc = ParseJsonObject(inputPayloadJson, nameof(inputPayloadJson));
        using var contextDoc = ParseJsonObject(contextDataJson, nameof(contextDataJson));

        var tokens = Tokenize(conditionExpression);
        if (tokens.Count == 0)
        {
            return true;
        }

        var parser = new Parser(tokens, inputDoc?.RootElement, contextDoc?.RootElement);
        var result = parser.ParseOr();
        parser.EnsureEnd();
        return result;
    }

    private static JsonDocument? ParseJsonObject(string? json, string paramName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new ConditionEvaluationException($"Invalid JSON in {paramName}: {ex.Message}");
        }
    }

    private enum TokenType
    {
        Identifier,
        String,
        Number,
        Boolean,
        Null,
        Equal,
        NotEqual,
        Greater,
        GreaterOrEqual,
        Less,
        LessOrEqual,
        And,
        Or,
        Not,
        LeftParen,
        RightParen
    }

    private sealed record Token(TokenType Type, string Text);

    private static List<Token> Tokenize(string input)
    {
        var tokens = new List<Token>();
        var i = 0;

        while (i < input.Length)
        {
            var ch = input[i];

            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            if (ch == '(')
            {
                tokens.Add(new Token(TokenType.LeftParen, "("));
                i++;
                continue;
            }

            if (ch == ')')
            {
                tokens.Add(new Token(TokenType.RightParen, ")"));
                i++;
                continue;
            }

            if (i + 1 < input.Length)
            {
                var two = input.Substring(i, 2);
                if (two == "==")
                {
                    tokens.Add(new Token(TokenType.Equal, two));
                    i += 2;
                    continue;
                }
                if (two == "!=")
                {
                    tokens.Add(new Token(TokenType.NotEqual, two));
                    i += 2;
                    continue;
                }
                if (two == ">=")
                {
                    tokens.Add(new Token(TokenType.GreaterOrEqual, two));
                    i += 2;
                    continue;
                }
                if (two == "<=")
                {
                    tokens.Add(new Token(TokenType.LessOrEqual, two));
                    i += 2;
                    continue;
                }
                if (two == "&&")
                {
                    tokens.Add(new Token(TokenType.And, two));
                    i += 2;
                    continue;
                }
                if (two == "||")
                {
                    tokens.Add(new Token(TokenType.Or, two));
                    i += 2;
                    continue;
                }
            }

            if (ch == '=')
            {
                tokens.Add(new Token(TokenType.Equal, "="));
                i++;
                continue;
            }
            if (ch == '>')
            {
                tokens.Add(new Token(TokenType.Greater, ">"));
                i++;
                continue;
            }
            if (ch == '<')
            {
                tokens.Add(new Token(TokenType.Less, "<"));
                i++;
                continue;
            }
            if (ch == '!')
            {
                tokens.Add(new Token(TokenType.Not, "!"));
                i++;
                continue;
            }

            if (ch == '"' || ch == '\'')
            {
                tokens.Add(ReadStringToken(input, ref i, ch));
                continue;
            }

            if (char.IsDigit(ch) || (ch == '-' && i + 1 < input.Length && char.IsDigit(input[i + 1])))
            {
                tokens.Add(ReadNumberToken(input, ref i));
                continue;
            }

            if (char.IsLetter(ch) || ch == '_')
            {
                tokens.Add(ReadWordToken(input, ref i));
                continue;
            }

            throw new ConditionEvaluationException($"Unexpected character '{ch}' at position {i} in condition expression.");
        }

        return tokens;
    }

    private static Token ReadStringToken(string input, ref int index, char quote)
    {
        index++; // skip opening quote
        var sb = new StringBuilder();
        var closed = false;

        while (index < input.Length)
        {
            var ch = input[index++];
            if (ch == '\\' && index < input.Length)
            {
                sb.Append(input[index++]);
                continue;
            }

            if (ch == quote)
            {
                closed = true;
                break;
            }

            sb.Append(ch);
        }

        if (!closed)
        {
            throw new ConditionEvaluationException("Unterminated string literal in condition expression.");
        }

        return new Token(TokenType.String, sb.ToString());
    }

    private static Token ReadNumberToken(string input, ref int index)
    {
        var start = index;
        if (input[index] == '-')
        {
            index++;
        }

        var hasDot = false;
        while (index < input.Length)
        {
            var ch = input[index];
            if (char.IsDigit(ch))
            {
                index++;
            }
            else if (ch == '.' && !hasDot)
            {
                hasDot = true;
                index++;
            }
            else
            {
                break;
            }
        }

        var raw = input[start..index];
        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
        {
            throw new ConditionEvaluationException($"Invalid numeric literal '{raw}' in condition expression.");
        }

        return new Token(TokenType.Number, raw);
    }

    private static Token ReadWordToken(string input, ref int index)
    {
        var start = index;
        while (index < input.Length)
        {
            var ch = input[index];
            if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '.')
            {
                index++;
            }
            else
            {
                break;
            }
        }

        var word = input[start..index];
        if (word.Equals("AND", StringComparison.OrdinalIgnoreCase))
        {
            return new Token(TokenType.And, word);
        }
        if (word.Equals("OR", StringComparison.OrdinalIgnoreCase))
        {
            return new Token(TokenType.Or, word);
        }
        if (word.Equals("true", StringComparison.OrdinalIgnoreCase) || word.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return new Token(TokenType.Boolean, word.ToLowerInvariant());
        }
        if (word.Equals("null", StringComparison.OrdinalIgnoreCase))
        {
            return new Token(TokenType.Null, "null");
        }

        return new Token(TokenType.Identifier, word);
    }

    private sealed class Parser(
        List<Token> tokens,
        JsonElement? inputRoot,
        JsonElement? contextRoot)
    {
        private int _pos;

        public bool ParseOr()
        {
            var left = ParseAnd();
            while (Match(TokenType.Or))
            {
                var right = ParseAnd();
                left = left || right;
            }
            return left;
        }

        private bool ParseAnd()
        {
            var left = ParseUnary();
            while (Match(TokenType.And))
            {
                var right = ParseUnary();
                left = left && right;
            }
            return left;
        }

        private bool ParseUnary()
        {
            if (Match(TokenType.Not))
            {
                return !ParseUnary();
            }

            return ParsePrimaryBoolean();
        }

        private bool ParsePrimaryBoolean()
        {
            if (Match(TokenType.LeftParen))
            {
                var inner = ParseOr();
                Expect(TokenType.RightParen, "Expected closing ')' in condition expression.");
                return inner;
            }

            var leftVal = ParseValue();

            if (Peek() is { } op && IsComparisonOperator(op.Type))
            {
                _pos++;
                var rightVal = ParseValue();
                return CompareValues(leftVal, op.Type, rightVal);
            }

            return leftVal.Kind switch
            {
                ValueKind.Boolean => leftVal.BoolValue,
                ValueKind.Null => false,
                _ => throw new ConditionEvaluationException(
                    "Condition expression term must evaluate to a boolean or comparison.")
            };
        }

        private EvalValue ParseValue()
        {
            var token = Peek() ?? throw new ConditionEvaluationException("Unexpected end of condition expression.");
            _pos++;

            return token.Type switch
            {
                TokenType.String => EvalValue.FromString(token.Text),
                TokenType.Number => EvalValue.FromNumber(decimal.Parse(token.Text, NumberStyles.Number, CultureInfo.InvariantCulture)),
                TokenType.Boolean => EvalValue.FromBool(token.Text == "true"),
                TokenType.Null => EvalValue.Null(),
                TokenType.Identifier => ResolveIdentifier(token.Text),
                _ => throw new ConditionEvaluationException($"Unexpected token '{token.Text}' in condition expression.")
            };
        }

        private EvalValue ResolveIdentifier(string path)
        {
            if (TryResolvePath(contextRoot, path, out var ctxElement))
            {
                return FromJsonElement(ctxElement);
            }

            if (TryResolvePath(inputRoot, path, out var inputElement))
            {
                return FromJsonElement(inputElement);
            }

            return EvalValue.Null();
        }

        private static bool TryResolvePath(JsonElement? root, string path, out JsonElement result)
        {
            result = default;
            if (!root.HasValue || root.Value.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var current = root.Value;
            var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);

            foreach (var segment in segments)
            {
                if (current.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                if (current.TryGetProperty(segment, out var exact))
                {
                    current = exact;
                    continue;
                }

                var matched = false;
                foreach (var prop in current.EnumerateObject())
                {
                    if (string.Equals(prop.Name, segment, StringComparison.OrdinalIgnoreCase))
                    {
                        current = prop.Value;
                        matched = true;
                        break;
                    }
                }

                if (!matched)
                {
                    return false;
                }
            }

            result = current;
            return true;
        }

        private static EvalValue FromJsonElement(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.String => EvalValue.FromString(element.GetString() ?? string.Empty),
            JsonValueKind.Number => element.TryGetDecimal(out var d)
                ? EvalValue.FromNumber(d)
                : EvalValue.FromNumber((decimal)element.GetDouble()),
            JsonValueKind.True => EvalValue.FromBool(true),
            JsonValueKind.False => EvalValue.FromBool(false),
            JsonValueKind.Null or JsonValueKind.Undefined => EvalValue.Null(),
            _ => EvalValue.FromString(element.GetRawText())
        };

        private static bool IsComparisonOperator(TokenType type) => type is
            TokenType.Equal or
            TokenType.NotEqual or
            TokenType.Greater or
            TokenType.GreaterOrEqual or
            TokenType.Less or
            TokenType.LessOrEqual;

        private static bool CompareValues(EvalValue left, TokenType op, EvalValue right)
        {
            if (left.Kind == ValueKind.Null || right.Kind == ValueKind.Null)
            {
                var bothNull = left.Kind == ValueKind.Null && right.Kind == ValueKind.Null;
                return op switch
                {
                    TokenType.Equal => bothNull,
                    TokenType.NotEqual => !bothNull,
                    _ => false
                };
            }

            if (left.Kind == ValueKind.Number && right.Kind == ValueKind.Number)
            {
                return op switch
                {
                    TokenType.Equal => left.NumberValue == right.NumberValue,
                    TokenType.NotEqual => left.NumberValue != right.NumberValue,
                    TokenType.Greater => left.NumberValue > right.NumberValue,
                    TokenType.GreaterOrEqual => left.NumberValue >= right.NumberValue,
                    TokenType.Less => left.NumberValue < right.NumberValue,
                    TokenType.LessOrEqual => left.NumberValue <= right.NumberValue,
                    _ => false
                };
            }

            if (left.Kind == ValueKind.Boolean && right.Kind == ValueKind.Boolean)
            {
                return op switch
                {
                    TokenType.Equal => left.BoolValue == right.BoolValue,
                    TokenType.NotEqual => left.BoolValue != right.BoolValue,
                    _ => throw new ConditionEvaluationException($"Operator '{op}' is not valid for boolean values.")
                };
            }

            if (left.Kind == ValueKind.String && right.Kind == ValueKind.String)
            {
                var comparison = string.Compare(left.StringValue, right.StringValue, StringComparison.Ordinal);
                return op switch
                {
                    TokenType.Equal => comparison == 0,
                    TokenType.NotEqual => comparison != 0,
                    TokenType.Greater => comparison > 0,
                    TokenType.GreaterOrEqual => comparison >= 0,
                    TokenType.Less => comparison < 0,
                    TokenType.LessOrEqual => comparison <= 0,
                    _ => false
                };
            }

            // Mismatched runtime types
            return op switch
            {
                TokenType.Equal => false,
                TokenType.NotEqual => true,
                _ => false
            };
        }

        private Token? Peek() => _pos < tokens.Count ? tokens[_pos] : null;

        private bool Match(TokenType type)
        {
            if (Peek()?.Type == type)
            {
                _pos++;
                return true;
            }
            return false;
        }

        private void Expect(TokenType type, string message)
        {
            if (!Match(type))
            {
                throw new ConditionEvaluationException(message);
            }
        }

        public void EnsureEnd()
        {
            if (_pos < tokens.Count)
            {
                throw new ConditionEvaluationException($"Unexpected trailing token '{tokens[_pos].Text}' in condition expression.");
            }
        }
    }

    private enum ValueKind
    {
        Null,
        String,
        Number,
        Boolean
    }

    private readonly record struct EvalValue(
        ValueKind Kind,
        string? StringValue,
        decimal NumberValue,
        bool BoolValue)
    {
        public static EvalValue Null() => new(ValueKind.Null, null, 0m, false);
        public static EvalValue FromString(string value) => new(ValueKind.String, value, 0m, false);
        public static EvalValue FromNumber(decimal value) => new(ValueKind.Number, null, value, false);
        public static EvalValue FromBool(bool value) => new(ValueKind.Boolean, null, 0m, value);
    }
}
