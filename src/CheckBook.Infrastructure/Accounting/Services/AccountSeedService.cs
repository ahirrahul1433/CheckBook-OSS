using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class AccountSeedService : IAccountSeedService
    {
        private readonly ApplicationDbContext _context;

        public AccountSeedService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task SeedDefaultAccountsAsync(int companyId)
        {
            var existingAccounts = await _context.Accounts
                .Where(x => x.CompanyId == companyId && x.AccountCode != null)
                .ToDictionaryAsync(x => x.AccountCode!);

            Account GetOrAddRoot(string code, string name, string group)
            {
                if (existingAccounts.TryGetValue(code, out var acc)) return acc;
                var newAcc = new Account { CompanyId = companyId, AccountCode = code, AccountName = name, AccountGroup = group, IsSystem = true };
                _context.Accounts.Add(newAcc);
                existingAccounts[code] = newAcc;
                return newAcc;
            }

            var assets = GetOrAddRoot("AST", "Assets", "Assets");
            var liabilities = GetOrAddRoot("LIA", "Liabilities", "Liabilities");
            var income = GetOrAddRoot("INC", "Income", "Income");
            var expenses = GetOrAddRoot("EXP", "Expenses", "Expenses");
            var equity = GetOrAddRoot("EQT", "Equity", "Equity");

            await _context.SaveChangesAsync();

            void AddChild(Account parent, string code, string name, string group)
            {
                if (existingAccounts.ContainsKey(code)) return;
                var newAcc = new Account { CompanyId = companyId, ParentAccountId = parent.Id, AccountCode = code, AccountName = name, AccountGroup = group, IsSystem = true };
                _context.Accounts.Add(newAcc);
                existingAccounts[code] = newAcc;
            }

            // Assets
            AddChild(assets, "AST001", "Cash", "Assets");
            AddChild(assets, "AST002", "Bank Account", "Assets");
            AddChild(assets, "AST003", "Inventory", "Assets");
            AddChild(assets, "AST004", "Accounts Receivable", "Assets");
            AddChild(assets, "AST005", "Fixed Assets", "Assets");
            AddChild(assets, "AST006", "GST Input", "Assets");
            AddChild(assets, "AST007", "Input CGST", "Assets");
            AddChild(assets, "AST008", "Input SGST", "Assets");
            AddChild(assets, "AST009", "Input IGST", "Assets");

            // Liabilities
            AddChild(liabilities, "LIA001", "Accounts Payable", "Liabilities");
            AddChild(liabilities, "LIA002", "GST Payable", "Liabilities");
            AddChild(liabilities, "LIA003", "Loans", "Liabilities");
            AddChild(liabilities, "LIA004", "GST Output", "Liabilities");
            AddChild(liabilities, "LIA005", "Output CGST", "Liabilities");
            AddChild(liabilities, "LIA006", "Output SGST", "Liabilities");
            AddChild(liabilities, "LIA007", "Output IGST", "Liabilities");

            // Income
            AddChild(income, "INC001", "Sales", "Direct Incomes");
            AddChild(income, "INC002", "Other Income", "Indirect Incomes");
            AddChild(income, "INC003", "Round Off Income", "Indirect Incomes");

            // Expenses
            AddChild(expenses, "EXP001", "Purchase", "Direct Expenses");
            AddChild(expenses, "EXP002", "Salary", "Indirect Expenses");
            AddChild(expenses, "EXP003", "Rent", "Indirect Expenses");
            AddChild(expenses, "EXP004", "Electricity", "Indirect Expenses");
            AddChild(expenses, "EXP005", "Transport", "Indirect Expenses");
            AddChild(expenses, "EXP006", "Cost of Goods Sold", "Direct Expenses");
            AddChild(expenses, "EXP007", "Stock Loss / Wastage", "Indirect Expenses");
            AddChild(expenses, "EXP008", "Round Off Expense", "Indirect Expenses");

            // Equity
            AddChild(equity, "EQT001", "Capital Account", "Equity");
            AddChild(equity, "EQT002", "Drawing Account", "Equity");
            AddChild(equity, "EQT003", "Opening Balance Equity", "Equity");

            await _context.SaveChangesAsync();
        }
    }
}






