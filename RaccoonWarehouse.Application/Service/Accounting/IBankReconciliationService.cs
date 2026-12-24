using RaccoonWarehouse.Domain.Accounting.Banks.DTOs;
namespace RaccoonWarehouse.Application.Service.Accounting;
public interface IBankReconciliationService
{
    // Setup
    Task<List<BankAccountDto>> GetBankAccountsAsync(bool includeInactive);
    Task<List<LookupItemDto>> GetBankGlAccountsAsync();
    Task<List<LookupItemDto>> GetCurrenciesAsync();
    Task<List<LookupItemDto>> GetCounterAccountsAsync();
    Task<int> SaveBankAccountAsync(BankAccountDto dto);

    // Statements
    Task<List<BankStatementDto>> GetStatementsAsync(int bankAccountId);
    Task<int> SaveStatementAsync(int bankAccountId, int? statementId, DateTime statementDate, decimal openingBalance, decimal closingBalance);
    Task<decimal> SuggestOpeningBalanceAsync(int bankAccountId, DateTime statementDate);
    Task DeleteStatementAsync(int statementId);
    Task AddLinesAsync(int statementId, List<StatementLineDto> lines);
    Task DeleteLineAsync(int statementLineId);

    // Matching
    Task<int> AutoMatchAsync(int statementId);
    Task MatchAsync(int statementLineId, int journalEntryLineId);
    Task UnmatchAsync(int statementLineId);
    Task<string> PostBankLineEntryAsync(int statementLineId, int counterAccountId);

    // Report
    Task<BankReconciliationReportDto> GetReconciliationAsync(int statementId);
}
