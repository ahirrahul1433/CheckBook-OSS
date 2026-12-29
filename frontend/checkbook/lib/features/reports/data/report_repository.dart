import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/utils/api_date.dart';
import '../domain/report_models.dart';

final reportRepositoryProvider = Provider<ReportRepository>((ref) {
  return ReportRepository(ref.watch(dioProvider));
});

class ReportRepository {
  ReportRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<PeriodSummaryDto>> getSalesSummary(
      DateTime fromDate, DateTime toDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/sales/summary',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
          'groupBy': 'Day',
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => PeriodSummaryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<PeriodSummaryDto>> getPurchaseSummary(
      DateTime fromDate, DateTime toDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/purchase/summary',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
          'groupBy': 'Day',
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => PeriodSummaryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<OutstandingDto>> getCustomerOutstanding(int companyId) {
    return _guard(() async {
      final response =
          await _dio.get('companies/$companyId/outstanding/customer');
      return (response.data as List<dynamic>)
          .map((e) => OutstandingDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<OutstandingDto>> getSupplierOutstanding(int companyId) {
    return _guard(() async {
      final response =
          await _dio.get('companies/$companyId/outstanding/supplier');
      return (response.data as List<dynamic>)
          .map((e) => OutstandingDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<Gstr1SummaryDto> getGstr1Summary(int companyId, int year, int month) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/reports/taxation/gstr1',
        queryParameters: {'year': year, 'month': month},
      );
      return Gstr1SummaryDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<Gstr3bSummaryDto> getGstr3bSummary(
      int companyId, int year, int month) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/reports/taxation/gstr3b',
        queryParameters: {'year': year, 'month': month},
      );
      return Gstr3bSummaryDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<List<TrialBalanceRowDto>> getTrialBalance(
      int companyId, int financialYearId, DateTime? asOfDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/TrialBalance',
        queryParameters: {
          'companyId': companyId,
          'financialYearId': financialYearId,
          if (asOfDate != null)
            'asOfDate': formatApiDate(asOfDate),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => TrialBalanceRowDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<AccountLedgerListItemDto>> getLedgerList({
    DateTime? fromDate,
    DateTime? toDate,
    String? search,
    String? city,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/accounting/ledger-list',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
          if (search != null && search.isNotEmpty) 'search': search,
          if (city != null && city.isNotEmpty) 'city': city,
        },
      );
      return (response.data as List<dynamic>)
          .map((e) =>
              AccountLedgerListItemDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<AccountLedgerStatementDto> getAccountLedger(
    int accountId, {
    DateTime? fromDate,
    DateTime? toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/accounting/ledger/$accountId',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
        },
      );
      return AccountLedgerStatementDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<FinancialStatementsDto> getFinancialStatements({
    DateTime? fromDate,
    DateTime? toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/accounting/financial-statements',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
        },
      );
      return FinancialStatementsDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<List<DayBookRowDto>> getDayBook({
    DateTime? fromDate,
    DateTime? toDate,
    String? voucherType,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/accounting/day-book',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
          if (voucherType != null && voucherType.isNotEmpty)
            'voucherType': voucherType,
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => DayBookRowDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<RouteSheetDto> getRouteSheet(
    int companyId, {
    String? area,
    required DateTime fromDate,
    required DateTime toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/reports/route-sheet',
        queryParameters: {
          if (area != null && area.isNotEmpty) 'area': area,
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
        },
      );
      return RouteSheetDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<List<CdnrReportDto>> getCdnrReport(int companyId, int year, int month) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/reports/taxation/cdnr',
        queryParameters: {'year': year, 'month': month},
      );
      return (response.data as List<dynamic>)
          .map((e) => CdnrReportDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<ExportedBinaryFile> exportGstr1Json(
      int companyId, int year, int month) {
    return _guard(() async {
      final response = await _dio.get<List<int>>(
        'companies/$companyId/reports/taxation/gstr1/export-json',
        queryParameters: {'year': year, 'month': month},
        options: Options(responseType: ResponseType.bytes),
      );
      final mm = month.toString().padLeft(2, '0');
      final fileName = _extractFileName(
        response.headers.value('content-disposition'),
        'GSTR1_$mm$year.json',
      );
      return ExportedBinaryFile(
        bytes: response.data ?? const [],
        fileName: fileName,
        mimeType: 'application/json',
      );
    });
  }

  Future<ExportedBinaryFile> exportGstExcel(
      int companyId, int year, int month) {
    return _guard(() async {
      final response = await _dio.get<List<int>>(
        'companies/$companyId/reports/taxation/gstr1/export-excel',
        queryParameters: {'year': year, 'month': month},
        options: Options(responseType: ResponseType.bytes),
      );
      final mm = month.toString().padLeft(2, '0');
      final fileName = _extractFileName(
        response.headers.value('content-disposition'),
        'GST_Return_${mm}_$year.xlsx',
      );
      return ExportedBinaryFile(
        bytes: response.data ?? const [],
        fileName: fileName,
        mimeType:
            'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
      );
    });
  }

  Future<OutstandingAgeingReportDto> getOutstandingAgeing(
    int companyId, {
    String type = 'Customer',
    DateTime? asOfDate,
    String? area,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/outstanding/ageing',
        queryParameters: {
          'type': type,
          if (asOfDate != null) 'asOfDate': formatApiDate(asOfDate),
          if (area != null && area.isNotEmpty) 'area': area,
        },
      );
      return OutstandingAgeingReportDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<Gstr2bReconciliationDto> reconcileGstr2b(
    int companyId,
    int year,
    int month,
    String gstr2bJson,
  ) {
    return _guard(() async {
      final response = await _dio.post(
        'companies/$companyId/reports/taxation/gstr2b/reconcile',
        data: {
          'year': year,
          'month': month,
          'gstr2bJson': gstr2bJson,
        },
      );
      return Gstr2bReconciliationDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<ExportedBinaryFile> exportGstr2bReconciliationExcel(
    int companyId, {
    required int year,
    required int month,
    required String gstr2bJson,
  }) {
    return _guard(() async {
      final response = await _dio.post<List<int>>(
        'companies/$companyId/reports/taxation/gstr2b/export-excel',
        data: {
          'year': year,
          'month': month,
          'gstr2bJson': gstr2bJson,
        },
        options: Options(responseType: ResponseType.bytes),
      );
      final mm = month.toString().padLeft(2, '0');
      final fileName = _extractFileName(
        response.headers.value('content-disposition'),
        'GSTR2B_Recon_${year}_$mm.xlsx',
      );
      return ExportedBinaryFile(
        bytes: response.data ?? const [],
        fileName: fileName,
        mimeType:
            'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
      );
    });
  }

  Future<String> setImsAction(
    int companyId,
    int invoiceId, {
    required String action,
    String? remarks,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'companies/$companyId/reports/taxation/ims/$invoiceId/action',
        data: {
          'action': action,
          'remarks': ?remarks,
        },
      );
      final map = response.data as Map<String, dynamic>;
      return map['imsAction'] as String? ?? action;
    });
  }

  Future<ScheduleIIIBalanceSheetDto> getScheduleIIIBalanceSheet(
    int companyId, {
    int? financialYearId,
    DateTime? asOfDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/reports/accounting/balance-sheet/schedule-iii',
        queryParameters: {
          'financialYearId': ?financialYearId,
          if (asOfDate != null) 'asOfDate': formatApiDate(asOfDate),
        },
      );
      return ScheduleIIIBalanceSheetDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<ExportedBinaryFile> exportEWayBillJson(
      int companyId, int invoiceId) {
    return _guard(() async {
      final response = await _dio.get<List<int>>(
        'companies/$companyId/reports/taxation/ewaybill/$invoiceId/export-json',
        options: Options(responseType: ResponseType.bytes),
      );
      final fileName = _extractFileName(
        response.headers.value('content-disposition'),
        'EWayBill_$invoiceId.json',
      );
      return ExportedBinaryFile(
        bytes: response.data ?? const [],
        fileName: fileName,
        mimeType: 'application/json',
      );
    });
  }

  Future<Gstr9SummaryDto> getGstr9Summary(
    int companyId, {
    DateTime? fromDate,
    DateTime? toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/reports/taxation/gstr9',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
        },
      );
      return Gstr9SummaryDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<ExportedBinaryFile> exportGstr9Excel(
    int companyId, {
    DateTime? fromDate,
    DateTime? toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get<List<int>>(
        'companies/$companyId/reports/taxation/gstr9/export-excel',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
        },
        options: Options(responseType: ResponseType.bytes),
      );
      final fileName = _extractFileName(
        response.headers.value('content-disposition'),
        'GSTR9_Annual.xlsx',
      );
      return ExportedBinaryFile(
        bytes: response.data ?? const [],
        fileName: fileName,
        mimeType:
            'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
      );
    });
  }

  Future<TdsTcsSummaryDto> getTdsTcsSummary(
    int companyId, {
    DateTime? fromDate,
    DateTime? toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/reports/taxation/tds-tcs-summary',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
        },
      );
      return TdsTcsSummaryDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<ExportedBinaryFile> exportTdsTcsExcel(
    int companyId, {
    DateTime? fromDate,
    DateTime? toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get<List<int>>(
        'companies/$companyId/reports/taxation/tds-tcs-summary/export-excel',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
        },
        options: Options(responseType: ResponseType.bytes),
      );
      final fileName = _extractFileName(
        response.headers.value('content-disposition'),
        'TDS_TCS_Summary.xlsx',
      );
      return ExportedBinaryFile(
        bytes: response.data ?? const [],
        fileName: fileName,
        mimeType:
            'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
      );
    });
  }

  Future<DemandForecastReportDto> getDemandForecast(
    int companyId, {
    int lookbackDays = 90,
    int leadTimeDays = 14,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/analytics/demand-forecast',
        queryParameters: {
          'lookbackDays': lookbackDays,
          'leadTimeDays': leadTimeDays,
        },
      );
      return DemandForecastReportDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<CashFlowForecastDto> getCashFlowForecast(
    int companyId, {
    int horizonDays = 90,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/analytics/cashflow-forecast',
        queryParameters: {'horizonDays': horizonDays},
      );
      return CashFlowForecastDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<CashBankBookDto> getCashOrBankBook({
    required bool isBank,
    required DateTime fromDate,
    required DateTime toDate,
    required int financialYearId,
    required int accountId,
  }) {
    return _guard(() async {
      final endpoint = isBank
          ? 'reports/accounting/Books/bankbook'
          : 'reports/accounting/Books/cashbook';
      final response = await _dio.get(
        endpoint,
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
          'financialYearId': financialYearId,
          'accountId': accountId,
        },
      );
      return CashBankBookDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<List<PartyWiseSummaryDto>> getCustomerWiseSales(
      DateTime fromDate, DateTime toDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/sales/customer-wise',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => PartyWiseSummaryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<ProductWiseSummaryDto>> getProductWiseSales(
      DateTime fromDate, DateTime toDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/sales/product-wise',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => ProductWiseSummaryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<ReportTaxSummaryDto>> getSalesTaxSummary(
      DateTime fromDate, DateTime toDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/sales/tax-summary',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => ReportTaxSummaryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<PartyWiseSummaryDto>> getSupplierWisePurchase(
      DateTime fromDate, DateTime toDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/purchase/supplier-wise',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => PartyWiseSummaryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<ProductWiseSummaryDto>> getProductWisePurchase(
      DateTime fromDate, DateTime toDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/purchase/product-wise',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => ProductWiseSummaryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<ReportTaxSummaryDto>> getPurchaseTaxSummary(
      DateTime fromDate, DateTime toDate) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/purchase/tax-summary',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => ReportTaxSummaryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<StockStatementDto>> getStockStatement(
    DateTime fromDate,
    DateTime toDate, {
    String? category,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/inventory/StockStatement',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
          if (category != null && category.trim().isNotEmpty)
            'category': category.trim(),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => StockStatementDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<StockValuationDto>> getStockValuation(
    DateTime asOfDate, {
    String? category,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/inventory/StockValuation',
        queryParameters: {
          'asOfDate': formatApiDate(asOfDate),
          if (category != null && category.trim().isNotEmpty)
            'category': category.trim(),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => StockValuationDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<NonMovingStockDto>> getNonMovingStock({
    int minDaysInactive = 90,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/inventory/NonMovingStock',
        queryParameters: {'minDaysInactive': minDaysInactive},
      );
      return (response.data as List<dynamic>)
          .map((e) => NonMovingStockDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<ReorderLevelDto>> getReorderLevelReport() {
    return _guard(() async {
      final response = await _dio.get('reports/inventory/ReorderLevelReport');
      return (response.data as List<dynamic>)
          .map((e) => ReorderLevelDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<ItemWiseGrossProfitDto>> getItemWiseGrossProfit(
    DateTime fromDate,
    DateTime toDate, {
    String? category,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/inventory/ItemWiseGrossProfit',
        queryParameters: {
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
          if (category != null && category.trim().isNotEmpty)
            'category': category.trim(),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => ItemWiseGrossProfitDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  static String _extractFileName(String? disposition, String fallback) {
    if (disposition == null || disposition.isEmpty) return fallback;
    final utf8Match = RegExp(r"filename\*=UTF-8''([^;]+)", caseSensitive: false)
        .firstMatch(disposition);
    if (utf8Match != null && utf8Match.group(1) != null) {
      return Uri.decodeComponent(utf8Match.group(1)!.trim());
    }
    final match = RegExp(r'filename="?([^";]+)"?', caseSensitive: false)
        .firstMatch(disposition);
    if (match != null && match.group(1) != null) {
      return match.group(1)!.trim();
    }
    return fallback;
  }
}
