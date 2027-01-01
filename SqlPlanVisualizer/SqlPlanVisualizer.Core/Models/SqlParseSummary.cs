namespace SqlPlanVisualizer.Core.Models
{
    /// <summary>
    /// Az SQL-szöveg feldolgozásának eredményét tárolja:
    /// az utasítások összefoglalóit és az esetleges hibaüzenetet.
    /// A feldolgozást sikeresnek jelzi, ha nincs hibaüzenet.
    /// </summary>
    public class SqlParseSummary
    {
        public string? ErrorMessage { get; set; }
        public bool IsSuccess => ErrorMessage is null;
        public List<SqlStatementSummary> Statements { get; set; } = new();
    }
}
