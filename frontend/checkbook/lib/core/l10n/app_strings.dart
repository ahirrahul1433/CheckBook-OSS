import 'package:flutter/widgets.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../storage/ui_preferences_storage.dart';

class AppStrings {
  const AppStrings(this.language);

  final AppLanguage language;

  bool get isGujarati => language == AppLanguage.gu;

  String pick(String en, String gu) => language == AppLanguage.gu ? gu : en;

  // Sidebar / Navigation
  String navLabel(String key) {
    if (language == AppLanguage.en) return key;
    return switch (key) {
      'Dashboard' => 'ડેશબોર્ડ',
      'AI Inbox' => 'AI ઇનબોક્સ',
      'Sales' => 'વેચાણ',
      'Purchase' => 'ખરીદી',
      'General Entry' => 'રોજમેળ / વાઉચર',
      'Account' => 'ખાતાવહી / પાર્ટી',
      'Product' => 'પ્રોડક્ટ / માલ',
      'Reports' => 'રિપોર્ટ્સ',
      'Company' => 'કંપની',
      'Settings' => 'સેટિંગ્સ',
      'New Sale' => 'નવું વેચાણ',
      'New Purchase' => 'નવી ખરીદી',
      'Sales Return' => 'વેચાણ પરત',
      'Purchase Return' => 'ખરીદી પરત',
      _ => key,
    };
  }

  // Dashboard KPIs
  String get todaysSales => pick("Today's Sales", 'આજનું વેચાણ');
  String get monthlySales => pick('Monthly Sales', 'માસિક વેચાણ');
  String get receivable => pick('Receivable', 'લેણું');
  String get payable => pick('Payable', 'દેવું');
  String get cashBalance => pick('Cash Balance', 'રોકડ સિલક');
  String get bankBalance => pick('Bank Balance', 'બેંક સિલક');
  String get stockValue => pick('Stock Value', 'સ્ટોક મૂલ્ય');
  String get netProfit => pick('Net Profit', 'ચોખ્ખો નફો');

  // Sales & Purchase
  String get newSale => pick('New Sale', 'નવું વેચાણ');
  String get newPurchase => pick('New Purchase', 'નવી ખરીદી');
  String get salesReturn => pick('Sales Return', 'વેચાણ પરત');
  String get purchaseReturn => pick('Purchase Return', 'ખરીદી પરત');
  String get salesInvoice => pick('Sales Invoice', 'વેચાણ બિલ');
  String get purchaseInvoice => pick('Purchase Invoice', 'ખરીદી બિલ');
  String get saveInvoice => pick('Save Invoice', 'બિલ સેવ કરો');

  // Vouchers
  String get payment => pick('Payment', 'ચુકવણી');
  String get receipt => pick('Receipt', 'આવક / રસીદ');
  String get contra => pick('Contra', 'કોન્ટ્રા');
  String get journal => pick('Journal', 'જર્નલ');
  String get newVoucher => pick('New Voucher', 'નવું વાઉચર');

  // Reports & GST
  String get trialBalance => pick('Trial Balance', 'કાચું સરવૈયું');
  String get profitAndLoss => pick('Profit & Loss', 'નફા-નુકસાન');
  String get tradingAndPl => pick('Trading & P&L', 'નફા-નુકસાન');
  String get balanceSheet => pick('Balance Sheet', 'પાકું સરવૈયું');
  String get ledger => pick('Ledger', 'ખાતાવહી');
  String get accountLedger => pick('Account Ledger', 'ખાતાવહી');
  String get outstanding => pick('Outstanding', 'બાકી ઉઘરાણી');
  String get gst => pick('GST', 'GST રિપોર્ટ્સ');
  String get gstSummary => pick('GST Summary', 'GST રિપોર્ટ્સ');
  String get gstr2bAutoRecon =>
      pick('GSTR-2B ITC Auto-Reconciliation', 'GSTR-2B ITC ઓટો-મેચિંગ');
  String get uploadGstr2bJson =>
      pick('Upload GSTR-2B JSON', 'GSTR-2B JSON અપલોડ કરો');
  String get exportReconExcel =>
      pick('Export Recon Excel', 'Excel રિપોર્ટ એક્સપોર્ટ કરો');

  // Dashboard Greetings & Overview
  String get goodMorning => pick('Good morning', 'સુપ્રભાત');
  String get goodAfternoon => pick('Good afternoon', 'શુભ બપોર');
  String get goodEvening => pick('Good evening', 'શુભ સાંજ');
  String get businessOverviewSubtitle => pick(
      "Here's your business overview for today.",
      'આજનો તમારા બિઝનેસનો સારાંશ.');
  String get quickActions => pick('Quick Actions', 'ઝડપી ક્રિયાઓ');
  String get quickActionReceipt => pick('Receipt', 'રસીદ');
  String get customer => pick('Customer', 'ગ્રાહક');
  String get supplier => pick('Supplier', 'સપ્લાયર');
  String get inventory => pick('Inventory', 'સ્ટોક / માલ');

  // Dashboard Charts & Cards
  String get salesPurchaseProfitTrend => pick(
      'Sales, Purchase & Profit Trend', 'વેચાણ, ખરીદી અને નફાનો ટ્રેન્ડ');
  String get monthly => pick('Monthly', 'માસિક');
  String get weekly => pick('Weekly', 'સાપ્તાહિક');
  String get daily => pick('Daily', 'દૈનિક');
  String get yearly => pick('Yearly', 'વાર્ષિક');
  String get noTransactionsInPeriod =>
      pick('No transactions in this period.', 'આ સમયગાળામાં કોઈ વ્યવહાર નથી.');
  String get pendingActions => pick('Pending Actions', 'બાકી કાર્યો');
  String get overdueReceivables => pick('Overdue Receivables', 'બાકી ઉઘરાણી');
  String get unpostedVouchers => pick('Unposted Vouchers', 'અનપોસ્ટેડ વાઉચર');
  String get lowStockItems => pick('Low Stock Items', 'ઓછો સ્ટોક');
  String get expiringStock30d =>
      pick('Expiring Stock (30d)', 'એક્સપાયર થતો સ્ટોક (30 દિવસ)');
  String get pendingCheques => pick('Pending Cheques', 'બાકી ચેક');
  String get cashAndBank => pick('Cash & Bank', 'રોકડ અને બેંક');
  String get totalLiquid => pick('Total Liquid', 'કુલ લિક્વિડ બેલેન્સ');
  String get aiGuardian => pick('AI Guardian', 'AI ગાર્ડિયન');
  String get runHealthAndAnomalyScan =>
      pick('Run Health & Anomaly Scan', 'હેલ્થ સ્કેન ચલાવો');
  String get monthEndHealthCheckTitle => pick(
      'Month-End Health Check & Anomaly Guardian', 'મહિનાના અંતનું હેલ્થ ચેક');
  String get runScanViewChecklist =>
      pick('Run Scan / View Checklist', 'સ્કેન / ચેકલિસ્ટ જુઓ');

  // App Updates
  String get appVersionAndUpdates =>
      pick('App Version & Updates', 'એપ વર્ઝન અને અપડેટ્સ');
  String get checkForUpdates => pick('Check for Updates', 'અપડેટ ચેક કરો');
  String get youAreOnLatestVersion =>
      pick('You are on the latest version', 'તમે નવીનતમ વર્ઝન પર છો');
  String get downloadUpdate => pick('Download Update', 'અપડેટ ડાઉનલોડ કરો');

  // Settings & Common Actions
  String get appearanceAndLanguage =>
      pick('Appearance & Language', 'દેખાવ અને ભાષા');
  String get themeMode => pick('Theme Mode', 'થીમ મોડ');
  String get pcCompactDensityMode =>
      pick('PC Compact Density Mode', 'PC કોમ્પેક્ટ મોડ');
  String get languageLabel => pick('Language', 'ભાષા');
  String get light => pick('Light', 'લાઇટ');
  String get dark => pick('Dark', 'ડાર્ક');
  String get system => pick('System', 'સિસ્ટમ');
  String get save => pick('Save', 'સેવ કરો');
  String get cancel => pick('Cancel', 'રદ કરો');
  String get search => pick('Search', 'શોધો');
  String get refresh => pick('Refresh', 'રિફ્રેશ');
  String get unsavedDraftSavedAt =>
      pick('Unsaved draft saved at', 'અનસેવ્ડ ડ્રાફ્ટ સેવ સમય');
  String get restoreDraft => pick('Restore Draft', 'ડ્રાફ્ટ પાછો લાવો');
  String get discard => pick('Discard', 'કાઢી નાખો');
  String get draftSaved => pick('Draft saved', 'ડ્રાફ્ટ સેવ થયો');

  // Dashboard Remaining Cards
  String get aiGuardianSubtitle => pick(
      'Smart anomaly detection & ledger health',
      'સ્માર્ટ અનિયમિતતા શોધ અને ખાતાવહી હેલ્થ');
  String get monthEndHealthCheckSubtitle => pick(
      'Run automated books audit, GST & TDS sanity checks',
      'ઓટોમેટિક બુક્સ ઓડિટ, GST અને TDS ચકાસણી ચલાવો');
  String get aiCashFlowPredictor => pick(
      'AI Cash-Flow Predictor & Demand Forecast',
      'AI કેશ-ફ્લો અને ડિમાન્ડ પૂર્વાનુમાન');
  String get aiCashFlowSubtitle => pick(
      '30/60/90-day liquidity outlook & inventory demand insights',
      '30/60/90 દિવસની રોકડ અને સ્ટોક ડિમાન્ડની આગાહી');
  String get openAiForecast => pick('Open AI Forecast', 'AI પૂર્વાનુમાન ખોલો');
  String get aiCaInABox => pick(
      'AI-CA-in-a-Box (Zero-CA Compliance Hub)',
      'AI-CA-ઇન-અ-બોક્સ (કમ્પ્લાયન્સ હબ)');
  String get aiCaInABoxSubtitle => pick(
      'Automated GST, TDS, trial balance & filing readiness',
      'ઓટોમેટિક GST, TDS, કાચું સરવૈયું અને ફાઇલિંગ તૈયારી');
  String get smartEntry => pick('Smart Entry', 'સ્માર્ટ એન્ટ્રી');
  String get openAiCaHub => pick('Open AI-CA Hub', 'AI-CA હબ ખોલો');
  String get lowStockAlerts => pick('Low Stock Alerts', 'ઓછા સ્ટોકની ચેતવણી');
  String get allStockHealthy =>
      pick('All stock levels are healthy', 'બધો સ્ટોક પૂરતો છે');
  String get receivablePayableAgeing =>
      pick('Receivable & Payable Ageing', 'લેણું અને દેવું એજિંગ');
  String get topCustomers => pick('Top Customers', 'ટોચના ગ્રાહકો');
  String get noDataYet =>
      pick('No data available yet.', 'હજી કોઈ માહિતી ઉપલબ્ધ નથી.');

  // AI Draft Inbox
  String get aiDraftInbox => pick('AI Draft Inbox', 'AI ડ્રાફ્ટ ઇનબોક્સ');
  String get pendingReview => pick('Pending Review', 'ચકાસણી બાકી');
  String get approvedHistory => pick('Approved / History', 'મંજૂર / ઇતિહાસ');
  String get noPendingDrafts =>
      pick('No pending AI drafts', 'કોઈ બાકી AI ડ્રાફ્ટ નથી');

  // Sales & Purchase Invoice Form
  String get newSalesInvoice => pick('New Sales Invoice', 'નવું વેચાણ બિલ');
  String get newPurchaseBill => pick('New Purchase Bill', 'નવું ખરીદી બિલ');
  String get editInvoice => pick('Edit Invoice', 'બિલ સુધારો');
  String get partyAccount => pick('Party / Account', 'પાર્ટી / ખાતું');
  String get invoiceDate => pick('Invoice Date', 'બિલ તારીખ');
  String get addLineItem => pick('Add Line Item', 'આઇટમ ઉમેરો');
  String get grandTotal => pick('Grand Total', 'કુલ રકમ');
  String get taxableValue => pick('Taxable Value', 'કરપાત્ર રકમ');
  String get totalGst => pick('Total GST', 'કુલ GST');
  String get roundOff => pick('Round Off', 'રાઉન્ડ ઓફ');

  // Vouchers
  String get newPayment => pick('New Payment', 'નવી ચુકવણી');
  String get newReceipt => pick('New Receipt', 'નવી આવક / રસીદ');
  String get newContra => pick('New Contra', 'નવી કોન્ટ્રા એન્ટ્રી');
  String get newJournal => pick('New Journal', 'નવી જર્નલ એન્ટ્રી');
  String get saveVoucher => pick('Save Voucher', 'વાઉચર સેવ કરો');

  // Company Selection / Master
  String get selectCompany => pick('Select Company', 'કંપની પસંદ કરો');
  String get chooseYourWorkspace =>
      pick('Choose Your Workspace', 'તમારું વર્કસ્પેસ પસંદ કરો');
  String get searchCompanies => pick('Search Companies', 'કંપની શોધો');
  String get createNewCompany =>
      pick('Create New Company', 'નવી કંપની બનાવો');
  String get continueLabel => pick('Continue', 'આગળ વધો');
  String get openLabel => pick('Open →', 'ખોલો →');
  String get companyMaster => pick('Company Master', 'કંપની માસ્ટર');
  String get saveChanges => pick('Save Changes', 'ફેરફારો સેવ કરો');
  String get switchCompany => pick('Switch Company', 'કંપની બદલો');

  // Settings & Numbering Series
  String get settingsTitle => pick('Settings', 'સેટિંગ્સ');
  String get numberingSeriesTitle => pick(
      'Transaction Document Numbering Series',
      'ટ્રાન્ઝેક્શન ડોક્યુમેન્ટ નંબરિંગ સિરીઝ');
  String get prefixLabel => pick('Prefix', 'પ્રીફિક્સ');
  String get saveSeries => pick('Save Series', 'સિરીઝ સેવ કરો');

  // Reports Headers & Tabs
  String get reportsTitle => pick('Reports', 'રિપોર્ટ્સ');
  String get daybook => pick('Daybook', 'રોજમેળ');
  String get salesRegister => pick('Sales Register', 'વેચાણ રજિસ્ટર');
  String get purchaseRegister => pick('Purchase Register', 'ખરીદી રજિસ્ટર');
  String get stockSummary => pick('Stock Summary', 'સ્ટોક સારાંશ');
}

final appStringsProvider = Provider<AppStrings>(
  (ref) => AppStrings(ref.watch(uiPreferencesProvider).language),
);

Widget withAppStrings(
  BuildContext context,
  Widget Function(AppStrings s) builder,
) {
  var hasScope = false;
  try {
    ProviderScope.containerOf(context, listen: false);
    hasScope = true;
  } on StateError {
    hasScope = false;
  }
  if (!hasScope) {
    return builder(const AppStrings(AppLanguage.en));
  }
  return Consumer(
    builder: (ctx, ref, _) => builder(ref.watch(appStringsProvider)),
  );
}
