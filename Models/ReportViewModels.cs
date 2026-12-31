namespace Backyard_Mech.Models
{
    public abstract class ReportViewModelBase
    {
        public string PeriodLabel { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
    }

    public class ReportMetricCard
    {
        public string Title { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string Badge { get; set; } = string.Empty;
        public string BadgeTone { get; set; } = "gray";
        public string Detail { get; set; } = string.Empty;
    }

    public class ReportChartData
    {
        public IReadOnlyList<string> Labels { get; set; } = Array.Empty<string>();
        public IReadOnlyList<decimal> Data { get; set; } = Array.Empty<decimal>();
        public IReadOnlyList<decimal> Billable { get; set; } = Array.Empty<decimal>();
        public IReadOnlyList<decimal> NonBillable { get; set; } = Array.Empty<decimal>();
        public IReadOnlyList<decimal> Active { get; set; } = Array.Empty<decimal>();
        public IReadOnlyList<decimal> Setup { get; set; } = Array.Empty<decimal>();
        public IReadOnlyList<decimal> Idle { get; set; } = Array.Empty<decimal>();
    }

    public class ReportsOverviewViewModel : ReportViewModelBase
    {
        public string PageDateLabel { get; set; } = string.Empty;
        public IReadOnlyList<ReportMetricCard> Metrics { get; set; } = Array.Empty<ReportMetricCard>();
        public IReadOnlySet<string> AvailableReports { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public class SalesRevenueReportViewModel : ReportViewModelBase
    {
        public string PeriodType { get; set; } = "month";
        public bool ReadOnlyTransactions { get; set; }
        public IReadOnlyList<ReportMetricCard> Metrics { get; set; } = Array.Empty<ReportMetricCard>();
        public IReadOnlyList<SalesRevenueReportRow> Rows { get; set; } = Array.Empty<SalesRevenueReportRow>();
        public ReportChartData RevenueChart { get; set; } = new();
        public IReadOnlyList<SalesRevenueBreakdownRow> ByService { get; set; } = Array.Empty<SalesRevenueBreakdownRow>();
        public IReadOnlyList<SalesRevenueBreakdownRow> ByCashier { get; set; } = Array.Empty<SalesRevenueBreakdownRow>();
        public IReadOnlyList<SalesRevenueBreakdownRow> ByPaymentMethod { get; set; } = Array.Empty<SalesRevenueBreakdownRow>();
    }

    public class SalesRevenueBreakdownRow
    {
        public string Name { get; set; } = string.Empty;
        public int TransactionCount { get; set; }
        public string Amount { get; set; } = string.Empty;
    }

    public class SalesRevenueReportRow
    {
        public string Date { get; set; } = string.Empty;
        public int InvoiceId { get; set; }
        public string Invoice { get; set; } = string.Empty;
        public string Customer { get; set; } = string.Empty;
        public string Vehicle { get; set; } = string.Empty;
        public string Service { get; set; } = string.Empty;
        public string Mechanic { get; set; } = string.Empty;
        public string Cashier { get; set; } = string.Empty;
        public string PaymentMethod { get; set; } = string.Empty;
        public string Paid { get; set; } = string.Empty;
        public string Balance { get; set; } = string.Empty;
        public string Amount { get; set; } = string.Empty;
        public decimal AmountValue { get; set; }
        public string Status { get; set; } = string.Empty;
        public string Tone { get; set; } = "gray";
    }

    public class LabourProductivityReportViewModel : ReportViewModelBase
    {
        public IReadOnlyList<ReportMetricCard> Metrics { get; set; } = Array.Empty<ReportMetricCard>();
        public IReadOnlyList<LabourProductivityReportRow> Rows { get; set; } = Array.Empty<LabourProductivityReportRow>();
        public ReportChartData LabourChart { get; set; } = new();
    }

    public class LabourProductivityReportRow
    {
        public string EmployeeName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string TotalHours { get; set; } = string.Empty;
        public string BillableHours { get; set; } = string.Empty;
        public string NonBillableHours { get; set; } = string.Empty;
        public string Utilization { get; set; } = string.Empty;
        public int CompletedJobs { get; set; }
        public string AverageTimePerJob { get; set; } = string.Empty;
    }

    public class BayUtilizationReportViewModel : ReportViewModelBase
    {
        public decimal? AverageUtilizationPercent { get; set; }
        public IReadOnlyList<ReportMetricCard> Metrics { get; set; } = Array.Empty<ReportMetricCard>();
        public IReadOnlyList<BayUtilizationReportRow> Rows { get; set; } = Array.Empty<BayUtilizationReportRow>();
        public ReportChartData BayChart { get; set; } = new();
    }

    public class BayUtilizationReportRow
    {
        public string BayIdentifier { get; set; } = string.Empty;
        public string HoursAvailable { get; set; } = string.Empty;
        public string HoursOccupied { get; set; } = string.Empty;
        public decimal OccupiedHoursValue { get; set; }
        public string UtilizationRate { get; set; } = string.Empty;
        public int JobsCompleted { get; set; }
        public string AverageJobDuration { get; set; } = string.Empty;
    }

    public class InventoryValueReportViewModel : ReportViewModelBase
    {
        public IReadOnlyList<ReportMetricCard> Metrics { get; set; } = Array.Empty<ReportMetricCard>();
        public IReadOnlyList<InventoryValueReportRow> Rows { get; set; } = Array.Empty<InventoryValueReportRow>();
        public ReportChartData InventoryChart { get; set; } = new();
    }

    public class InventoryValueReportRow
    {
        public int PartId { get; set; }
        public string PartNumber { get; set; } = string.Empty;
        public string PartName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Supplier { get; set; } = string.Empty;
        public string QuantityInStock { get; set; } = string.Empty;
        public string UnitCost { get; set; } = string.Empty;
        public string TotalValue { get; set; } = string.Empty;
        public decimal TotalValueAmount { get; set; }
        public string ReorderLevel { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string StatusTone { get; set; } = "profit";
    }

    public class LowStockPartsReportViewModel : ReportViewModelBase
    {
        public IReadOnlyList<ReportMetricCard> Metrics { get; set; } = Array.Empty<ReportMetricCard>();
        public IReadOnlyList<LowStockPartsReportRow> Rows { get; set; } = Array.Empty<LowStockPartsReportRow>();
    }

    public class LowStockPartsReportRow
    {
        public int PartId { get; set; }
        public string PartNumber { get; set; } = string.Empty;
        public string PartName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string CurrentStock { get; set; } = string.Empty;
        public string ReorderLevel { get; set; } = string.Empty;
        public string ShortageQuantity { get; set; } = string.Empty;
        public string Supplier { get; set; } = string.Empty;
        public string LastOrdered { get; set; } = string.Empty;
        public string UrgencyStatus { get; set; } = string.Empty;
        public string UrgencyTone { get; set; } = "yellow";
    }

    public class ProfitabilityReportViewModel : ReportViewModelBase
    {
        public IReadOnlyList<ReportMetricCard> Metrics { get; set; } = Array.Empty<ReportMetricCard>();
        public IReadOnlyList<ProfitabilityReportRow> Rows { get; set; } = Array.Empty<ProfitabilityReportRow>();
        public ReportChartData ProfitChart { get; set; } = new();
    }

    public class ProfitabilityReportRow
    {
        public string ServiceType { get; set; } = string.Empty;
        public string JobsCount { get; set; } = string.Empty;
        public string Revenue { get; set; } = string.Empty;
        public decimal RevenueAmount { get; set; }
        public string LabourCost { get; set; } = string.Empty;
        public string PartsCost { get; set; } = string.Empty;
        public string TotalCost { get; set; } = string.Empty;
        public string Profit { get; set; } = string.Empty;
        public string Margin { get; set; } = string.Empty;
        public string MarginTone { get; set; } = "green";
    }

    public class ToolLossesReportViewModel : ReportViewModelBase
    {
        public IReadOnlyList<ReportMetricCard> Metrics { get; set; } = Array.Empty<ReportMetricCard>();
        public IReadOnlyList<ToolLossReportRow> Rows { get; set; } = Array.Empty<ToolLossReportRow>();
    }

    public class ToolLossReportRow
    {
        public int ToolId { get; set; }
        public string ToolCode { get; set; } = string.Empty;
        public string ToolName { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string LastAssignedTo { get; set; } = string.Empty;
        public string CheckoutDate { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string StatusTone { get; set; } = "gray";
        public string ReplacementCost { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
    }
}
