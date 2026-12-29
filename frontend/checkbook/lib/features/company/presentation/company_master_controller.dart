import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_error.dart';
import '../../../core/network/tenant_request_guard.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/company_repository.dart';
import '../domain/company_models.dart';

class CompanyMasterState {
  final bool isLoading;
  final String? error;
  final CompanyDto? company;
  final bool isSuccess;

  CompanyMasterState({
    this.isLoading = false,
    this.error,
    this.company,
    this.isSuccess = false,
  });

  CompanyMasterState copyWith({
    bool? isLoading,
    String? error,
    CompanyDto? company,
    bool? isSuccess,
    bool clearError = false,
  }) {
    return CompanyMasterState(
      isLoading: isLoading ?? this.isLoading,
      error: clearError ? null : (error ?? this.error),
      company: company ?? this.company,
      isSuccess: isSuccess ?? this.isSuccess,
    );
  }
}

class CompanyMasterController extends Notifier<CompanyMasterState> {
  late CompanyRepository _repository;
  int? _companyId;

  @override
  CompanyMasterState build() {
    _repository = ref.watch(companyRepositoryProvider);
    final authState = ref.watch(authNotifierProvider);
    _companyId = authState.activeContext?.company.id;

    if (_companyId != null) {
      Future.microtask(() => _loadCompany(_companyId!));
    }

    return CompanyMasterState();
  }

  Future<void> _loadCompany(int id) async {
    if (!ref.mounted) return;
    state = state.copyWith(isLoading: true, clearError: true);
    try {
      final comp = await _repository.getCompany(id);
      if (!ref.mounted) return;
      state = state.copyWith(isLoading: false, company: comp);
    } catch (e) {
      if (!ref.mounted || TenantRequestGuard.isTenantSwitchCancel(e)) return;
      state = state.copyWith(
        isLoading: false,
        error: toApiException(
          e,
          fallback: 'Failed to load company details.',
        ).message,
      );
    } finally {
      if (ref.mounted && state.isLoading) {
        state = state.copyWith(isLoading: false);
      }
    }
  }

  Future<bool> saveCompany(CompanyCreateDto dto) async {
    if (!ref.mounted || state.isLoading) return false;
    state = state.copyWith(isLoading: true, clearError: true, isSuccess: false);
    try {
      if (_companyId != null) {
        await _repository.updateCompany(_companyId!, dto);
        if (!ref.mounted) return false;
        ref
            .read(authNotifierProvider.notifier)
            .updateActiveCompanyRegistrationType(dto.registrationType);
        await _loadCompany(_companyId!);
      } else {
        await _repository.createCompany(dto);
      }
      if (!ref.mounted) return false;
      state = state.copyWith(isLoading: false, isSuccess: true);
      return true;
    } catch (e) {
      if (!ref.mounted || TenantRequestGuard.isTenantSwitchCancel(e)) {
        return false;
      }
      state = state.copyWith(
        isLoading: false,
        error: toApiException(e, fallback: 'Failed to save company.').message,
      );
      return false;
    } finally {
      if (ref.mounted && state.isLoading) {
        state = state.copyWith(isLoading: false);
      }
    }
  }

  Future<bool> deleteCurrentCompany() async {
    if (_companyId == null || state.isLoading) return false;
    state = state.copyWith(isLoading: true, clearError: true, isSuccess: false);
    try {
      await _repository.deleteCompany(_companyId!);
      if (!ref.mounted) return false;
      state = state.copyWith(isLoading: false, isSuccess: true);
      return true;
    } catch (e) {
      if (!ref.mounted || TenantRequestGuard.isTenantSwitchCancel(e)) {
        return false;
      }
      state = state.copyWith(
        isLoading: false,
        error: toApiException(e, fallback: 'Failed to delete company.').message,
      );
      return false;
    } finally {
      if (ref.mounted && state.isLoading) {
        state = state.copyWith(isLoading: false);
      }
    }
  }
}

final companyMasterControllerProvider =
    NotifierProvider.autoDispose<CompanyMasterController, CompanyMasterState>(
      () {
        return CompanyMasterController();
      },
    );

final isGstCompanyProvider = Provider<bool>((ref) {
  final activeCompany = ref.watch(authNotifierProvider).activeContext?.company;
  return activeCompany == null || activeCompany.registrationType != 3;
});
