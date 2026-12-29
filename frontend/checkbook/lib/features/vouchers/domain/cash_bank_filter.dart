import 'voucher_models.dart';

/// Strict Cash & Bank account filter used across Payment, Receipt, Contra,
/// Quick Register, and Smart Entry forms.
///
/// Only accounts belonging to `Cash-in-hand` or `Bank Accounts` are allowed.
/// Non-cash ledger accounts (Debtors, Creditors, Inventory, Fixed Assets,
/// Duties & Taxes, Expenses, Income) are strictly excluded even when matched
/// by name. For legacy rows with a blank `accountGroup`, falls back to the
/// standard seed codes `AST001` (Cash) and `AST002` (Bank).
bool isCashOrBankAccount(AccountDto account) {
  final group = account.accountGroup.trim().toLowerCase();
  if (group.isNotEmpty) {
    return group == 'cash-in-hand' || group == 'bank accounts';
  }
  final code = account.accountCode.trim().toUpperCase();
  return code == 'AST001' || code == 'AST002';
}

bool isCashAccount(AccountDto account) {
  final group = account.accountGroup.trim().toLowerCase();
  if (group.isNotEmpty) {
    return group == 'cash-in-hand';
  }
  return account.accountCode.trim().toUpperCase() == 'AST001';
}

bool isBankAccount(AccountDto account) {
  final group = account.accountGroup.trim().toLowerCase();
  if (group.isNotEmpty) {
    return group == 'bank accounts';
  }
  return account.accountCode.trim().toUpperCase() == 'AST002';
}
