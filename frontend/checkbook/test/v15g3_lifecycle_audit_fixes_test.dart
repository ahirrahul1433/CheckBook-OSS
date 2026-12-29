import 'dart:async';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/company_repository.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

class _TestAuthNotifier extends AuthNotifier {
  @override
  AuthState build() => AuthState(
        status: AuthStatus.authenticated,
        user: LoginResponse(
          message: 'ok',
          token: 'tok',
          userId: 1,
          companyId: 1,
          fullName: 'Admin',
          userName: 'admin',
          role: 'Admin',
        ),
        activeContext: CompanyContextResponse(
          company: AuthorizedCompany(id: 1, companyName: 'Test Co'),
          financialYear: {'id': 1, 'yearName': '2026-27'},
          accessMode: 'ReadWrite',
        ),
      );
}

class _DelayedCompanyRepository implements CompanyRepository {
  Completer<CompanyDto>? getCompleter;
  Completer<void>? updateCompleter;

  @override
  Future<CompanyDto> getCompany(int id) => getCompleter!.future;

  @override
  Future<void> updateCompany(int id, CompanyCreateDto dto) =>
      updateCompleter!.future;

  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}

CompanyDto _dummyCompany() => CompanyDto(
      id: 1,
      companyName: 'Test Co',
      companyCode: 'TC01',
      city: 'Surat',
      pinCode: '395001',
      pan: 'AABCM1234F',
      ownerName: 'Owner',
      mobileNo: '9876543210',
      email: 'a@b.com',
      address: 'Addr',
      gstNo: '24AAAAA0000A1Z5',
      stateCode: '24',
      registrationType: RegistrationType.regular,
      businessType: 'Proprietorship',
      isActive: true,
    );

void main() {
  group('v1.5-G3 Lifecycle Audit Fixes', () {
    test(
        'P2-013: CompanyMasterController completes safely when disposed during _loadCompany',
        () async {
      final repo = _DelayedCompanyRepository()..getCompleter = Completer();
      final container = ProviderContainer(
        overrides: [
          authNotifierProvider.overrideWith(() => _TestAuthNotifier()),
          companyRepositoryProvider.overrideWithValue(repo),
        ],
      );

      // Trigger build + microtask _loadCompany
      container.read(companyMasterControllerProvider);
      await Future<void>.delayed(Duration.zero);

      // Dispose container while getCompany is still pending
      container.dispose();

      // Complete pending future; must not throw StateError
      repo.getCompleter!.complete(_dummyCompany());
      await Future<void>.delayed(Duration.zero);
    });

    test(
        'P2-013: CompanyMasterController completes safely when disposed during saveCompany',
        () async {
      final repo = _DelayedCompanyRepository()
        ..getCompleter = (Completer<CompanyDto>()..complete(_dummyCompany()))
        ..updateCompleter = Completer<void>();

      final container = ProviderContainer(
        overrides: [
          authNotifierProvider.overrideWith(() => _TestAuthNotifier()),
          companyRepositoryProvider.overrideWithValue(repo),
        ],
      );

      container.listen(companyMasterControllerProvider, (_, _) {});
      final notifier = container.read(companyMasterControllerProvider.notifier);
      await Future<void>.delayed(Duration.zero);

      final saveFuture = notifier.saveCompany(
        CompanyCreateDto(
          companyName: 'Updated Co',
          companyCode: 'TC01',
          city: 'Surat',
          pinCode: '395001',
          pan: 'AABCM1234F',
          ownerName: 'Owner',
          mobileNo: '9876543210',
          email: 'a@b.com',
          address: 'Addr',
          gstNo: '24AAAAA0000A1Z5',
          stateCode: '24',
          registrationType: 1,
        ),
      );

      // Dispose container while updateCompany is still pending
      container.dispose();

      // Complete pending future; must return false cleanly without StateError
      repo.updateCompleter!.complete();
      final saved = await saveFuture;
      expect(saved, isFalse);
    });
  });
}
