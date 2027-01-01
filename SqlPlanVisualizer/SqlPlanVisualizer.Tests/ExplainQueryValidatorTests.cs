using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests
{
    public class ExplainQueryValidatorTests
    {
        [Theory]
        [InlineData("WITH selected AS (SELECT customer_id FROM customers) SELECT * FROM selected;")]
        [InlineData("SELECT ';' AS text; -- A pontosvessző itt nem külön utasítás")]
        public void Validate_SupportedSelect_DoesNotThrow(string sql)
        {
            var validator = new ExplainQueryValidator();

            validator.Validate(sql);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" \t\r\n")]
        public async Task MissingSql_IsRejectedByValidatorAndExplainService(string? sql)
        {
            var error = Assert.ThrowsAny<ArgumentException>(() => new ExplainQueryValidator().Validate(sql!));
            Assert.Equal("sql", error.ParamName);

            var service = new PostgreSqlExplainService();
            var estimated = await Assert.ThrowsAnyAsync<ArgumentException>(() => service.GetEstimatedPlanAsync(new(), "", sql!));
            var actual = await Assert.ThrowsAnyAsync<ArgumentException>(() => service.GetActualPlanAsync(new(), "", sql!));
            Assert.Equal("sql", estimated.ParamName);
            Assert.Equal("sql", actual.ParamName);
        }

        [Theory]
        [InlineData("")]
        [InlineData("SELECT FROM;")]
        public async Task ExplainService_CancellationStopsBeforeSqlValidation(string sql)
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var service = new PostgreSqlExplainService();

            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.GetEstimatedPlanAsync(new(), "", sql, cancellation.Token));

            Assert.Equal(cancellation.Token, error.CancellationToken);
        }

        [Theory]
        [InlineData("SELECT 1; SELECT 2;")]
        [InlineData("DELETE FROM customers;")]
        [InlineData("SELECT * INTO customers_copy FROM customers;")]
        [InlineData("SELECT * FROM customers FOR UPDATE;")]
        [InlineData("WITH deleted AS (DELETE FROM customers RETURNING *) SELECT * FROM deleted;")]
        [InlineData("SELECT * FROM (SELECT * FROM customers FOR UPDATE) AS locked;")]
        public void Validate_UnsupportedStatement_ThrowsArgumentException(string sql)
        {
            var validator = new ExplainQueryValidator();

            Assert.Throws<ArgumentException>(() => validator.Validate(sql));
        }

        [Fact]
        public void Validate_InvalidSql_ThrowsFormatException()
        {
            var validator = new ExplainQueryValidator();

            Assert.Throws<FormatException>(() => validator.Validate("SELECT FROM;"));
        }
    }
}
