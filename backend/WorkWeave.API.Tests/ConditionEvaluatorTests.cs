using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Tests;

public class ConditionEvaluatorTests
{
    private readonly ConditionEvaluator _evaluator = new();

    [Fact]
    public void Evaluate_NullOrWhitespaceCondition_ReturnsTrue()
    {
        Assert.True(_evaluator.Evaluate(null, """{"amount": 100}"""));
        Assert.True(_evaluator.Evaluate("   ", """{"amount": 100}"""));
    }

    [Theory]
    [InlineData("""department == "Finance" """, true)]
    [InlineData("""department == 'Finance' """, true)]
    [InlineData("""department = "Finance" """, true)]
    [InlineData("""department != "IT" """, true)]
    [InlineData("""department == "IT" """, false)]
    [InlineData("""amount > 1000""", true)]
    [InlineData("""amount >= 1500.50""", true)]
    [InlineData("""amount < 1500.50""", false)]
    [InlineData("""amount <= 1500.50""", true)]
    [InlineData("""isUrgent == true""", true)]
    [InlineData("""isUrgent""", true)]
    [InlineData("""!isBlocked""", true)]
    [InlineData("""notes == null""", true)]
    [InlineData("""missingField == null""", true)]
    [InlineData("""customer.tier == "Gold" """, true)]
    public void Evaluate_ComparisonsAndNestedPaths_ReturnsExpected(string expression, bool expected)
    {
        const string json = """
        {
          "department": "Finance",
          "amount": 1500.50,
          "isUrgent": true,
          "isBlocked": false,
          "notes": null,
          "customer": { "tier": "Gold" }
        }
        """;

        Assert.Equal(expected, _evaluator.Evaluate(expression, json));
    }

    [Theory]
    [InlineData("""amount > 1000 && department == "Finance" """, true)]
    [InlineData("""amount > 1000 AND department == "HR" """, false)]
    [InlineData("""amount > 5000 || department == "Finance" """, true)]
    [InlineData("""amount > 5000 OR department == "HR" """, false)]
    [InlineData("""(amount > 5000 || isUrgent == true) && customer.tier == "Gold" """, true)]
    [InlineData("""amount > 5000 || (isUrgent == false && customer.tier == "Gold")""", false)]
    public void Evaluate_LogicalAndOrGrouping_ReturnsExpected(string expression, bool expected)
    {
        const string json = """
        {
          "department": "Finance",
          "amount": 1500,
          "isUrgent": true,
          "customer": { "tier": "Gold" }
        }
        """;

        Assert.Equal(expected, _evaluator.Evaluate(expression, json));
    }

    [Fact]
    public void Evaluate_ContextOverridesInputPayload()
    {
        const string inputJson = """{"status": "Draft", "amount": 500}""";
        const string contextJson = """{"amount": 2500}""";

        Assert.True(_evaluator.Evaluate("""amount > 2000 && status == "Draft" """, inputJson, contextJson));
    }

    [Theory]
    [InlineData("""amount > "unterminated""")]
    [InlineData("""(amount > 100""")]
    [InlineData("""amount >> 100""")]
    [InlineData("""amount > 100 extra""")]
    public void Evaluate_InvalidSyntax_ThrowsConditionEvaluationException(string invalidExpression)
    {
        Assert.Throws<ConditionEvaluationException>(() =>
            _evaluator.Evaluate(invalidExpression, """{"amount": 200}"""));
    }
}
