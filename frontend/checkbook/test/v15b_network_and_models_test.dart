import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:checkbook/core/network/api_error.dart';
import 'package:checkbook/core/network/api_url_resolver.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';

void main() {
  group('v1.5-B network error and URL resilience', () {
    test('toApiException maps HTTP 409 to ApiErrorKind.conflict with server message and fallback', () {
      final withMessage = DioException(
        requestOptions: RequestOptions(path: '/invoices/1'),
        type: DioExceptionType.badResponse,
        response: Response(
          requestOptions: RequestOptions(path: '/invoices/1'),
          statusCode: 409,
          data: {'message': 'Invoice was already modified by another cashier.'},
        ),
      );
      final parsedWithMsg = toApiException(withMessage);
      expect(parsedWithMsg.kind, ApiErrorKind.conflict);
      expect(parsedWithMsg.statusCode, 409);
      expect(parsedWithMsg.message, 'Invoice was already modified by another cashier.');

      final withoutMessage = DioException(
        requestOptions: RequestOptions(path: '/invoices/1'),
        type: DioExceptionType.badResponse,
        response: Response(
          requestOptions: RequestOptions(path: '/invoices/1'),
          statusCode: 409,
          data: <String, dynamic>{},
        ),
      );
      final parsedFallback = toApiException(withoutMessage);
      expect(parsedFallback.kind, ApiErrorKind.conflict);
      expect(parsedFallback.statusCode, 409);
      expect(parsedFallback.message, contains('conflicts with an active operation'));
    });

    test('ApiUrlResolver enforces HTTPS for public remote hosts while allowing loopback and RFC1918 LAN IPs', () {
      expect(
        () => ApiUrlResolver.normalizeAndValidate(
          'http://erp.example.com/api/',
          allowCleartextRemote: false,
        ),
        throwsFormatException,
      );

      expect(
        ApiUrlResolver.normalizeAndValidate(
          'https://erp.example.com/api',
          allowCleartextRemote: false,
        ),
        'https://erp.example.com/api/',
      );
      expect(
        ApiUrlResolver.normalizeAndValidate(
          'http://127.0.0.1:5000/api',
          allowCleartextRemote: false,
        ),
        'http://127.0.0.1:5000/api/',
      );
      expect(
        ApiUrlResolver.normalizeAndValidate(
          'http://192.168.1.50:5000/api',
          allowCleartextRemote: false,
        ),
        'http://192.168.1.50:5000/api/',
      );
      expect(
        ApiUrlResolver.normalizeAndValidate(
          'http://10.0.0.5:5000/api',
          allowCleartextRemote: false,
        ),
        'http://10.0.0.5:5000/api/',
      );
    });
  });

  group('v1.5-B DTO model safety', () {
    test('CompanyDto and CompanyCreateDto preserve timezone and default missing/blank to Asia/Kolkata', () {
      final explicit = CompanyDto.fromJson({
        'id': 1,
        'companyName': 'Demo Corp',
        'companyCode': 'MC01',
        'timezone': 'Asia/Dubai',
        'registrationType': 1,
        'isActive': true,
      });
      expect(explicit.timezone, 'Asia/Dubai');

      final missing = CompanyDto.fromJson({
        'id': 2,
        'companyName': 'Demo India',
        'companyCode': 'MI01',
        'registrationType': 1,
        'isActive': true,
      });
      expect(missing.timezone, 'Asia/Kolkata');

      final blank = CompanyDto.fromJson({
        'id': 3,
        'companyName': 'Demo Blank',
        'companyCode': 'MB01',
        'timezone': '   ',
        'registrationType': 1,
        'isActive': true,
      });
      expect(blank.timezone, 'Asia/Kolkata');

      final createDefault = CompanyCreateDto(
        companyName: 'Test',
        companyCode: 'T1',
        city: 'Rajkot',
        pinCode: '360001',
        pan: 'ABCDE1234F',
        ownerName: 'Owner',
        mobileNo: '9876543210',
        email: 'a@b.com',
        address: 'Main Rd',
        gstNo: '24ABCDE1234F1Z5',
        stateCode: '24',
        registrationType: 1,
      );
      expect(createDefault.toJson()['timezone'], 'Asia/Kolkata');

      final createCustom = CompanyCreateDto(
        companyName: 'Test',
        companyCode: 'T2',
        city: 'Dubai',
        pinCode: '00000',
        pan: 'ABCDE1234F',
        ownerName: 'Owner',
        mobileNo: '9876543210',
        email: 'a@b.com',
        address: 'Main Rd',
        gstNo: '24ABCDE1234F1Z5',
        stateCode: '24',
        timezone: 'Asia/Dubai',
        registrationType: 1,
      );
      expect(createCustom.toJson()['timezone'], 'Asia/Dubai');
    });

    test('DashboardTrendPointDto.fromJson handles null or invalid date without throwing', () {
      final fromNull = DashboardTrendPointDto.fromJson({
        'date': null,
        'periodLabel': 'Apr',
        'salesAmount': 100,
        'purchaseAmount': 50,
        'profitAmount': 50,
      });
      expect(fromNull.date, DateTime.fromMillisecondsSinceEpoch(0, isUtc: true));
      expect(fromNull.periodLabel, 'Apr');

      final fromInvalid = DashboardTrendPointDto.fromJson({
        'date': 'not-a-valid-date',
        'periodLabel': 'May',
        'salesAmount': 200,
        'purchaseAmount': 80,
        'profitAmount': 120,
      });
      expect(fromInvalid.date, DateTime.fromMillisecondsSinceEpoch(0, isUtc: true));
      expect(fromInvalid.salesAmount, 200);
    });
  });
}
