import 'package:material_ui/material_ui.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';

import '../../../app/theme/theme.dart';
import '../../../core/constants/indian_gst_states.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/network/api_error.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/widgets/indian_state_dropdown.dart';
import '../../auth/domain/auth_models.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/company_backup_repository.dart';
import '../domain/company_backup_models.dart';
import '../domain/company_models.dart';
import 'company_master_controller.dart';
import 'financial_year_manager.dart';
import 'widgets/company_restore_dialog.dart';

class CompanyMasterScreen extends ConsumerStatefulWidget {
  const CompanyMasterScreen({super.key});

  @override
  ConsumerState<CompanyMasterScreen> createState() =>
      _CompanyMasterScreenState();
}

class _CompanyMasterScreenState extends ConsumerState<CompanyMasterScreen> {
  final _formKey = GlobalKey<FormState>();

  // Controllers
  final _nameCtrl = TextEditingController();
  final _codeCtrl = TextEditingController();
  final _addressCtrl = TextEditingController();
  final _cityCtrl = TextEditingController();
  final _pinCtrl = TextEditingController();
  final _phoneCtrl = TextEditingController();
  final _emailCtrl = TextEditingController();
  final _panCtrl = TextEditingController();
  final _gstinCtrl = TextEditingController();
  final _upiIdCtrl = TextEditingController();
  final _ownerCtrl = TextEditingController();

  IndianGstState? _selectedState;
  RegistrationType _registrationType = RegistrationType.regular;
  String _businessType = CompanyBusinessTypes.proprietorship;

  int? _populatedCompanyId;
  int? _exportingCompanyId;

  @override
  void dispose() {
    _nameCtrl.dispose();
    _codeCtrl.dispose();
    _addressCtrl.dispose();
    _cityCtrl.dispose();
    _pinCtrl.dispose();
    _phoneCtrl.dispose();
    _emailCtrl.dispose();
    _panCtrl.dispose();
    _gstinCtrl.dispose();
    _upiIdCtrl.dispose();
    _ownerCtrl.dispose();
    super.dispose();
  }

  void _populateForm(CompanyDto comp) {
    _nameCtrl.text = comp.companyName;
    _codeCtrl.text = comp.companyCode;
    _addressCtrl.text = comp.address;
    _cityCtrl.text = comp.city;
    _selectedState = resolveIndianGstState(
      stateCode: comp.stateCode,
      gstin: comp.gstNo,
    );
    _pinCtrl.text = comp.pinCode;
    _phoneCtrl.text = comp.mobileNo;
    _emailCtrl.text = comp.email;
    _panCtrl.text = comp.pan;
    _gstinCtrl.text = comp.gstNo;
    _upiIdCtrl.text = comp.upiId ?? '';
    _ownerCtrl.text = comp.ownerName;
    _registrationType = comp.registrationType;
    _businessType = comp.businessType;
    _populatedCompanyId = comp.id;
  }

  Future<void> _handleSave() async {
    if (!_formKey.currentState!.validate()) return;

    final dto = CompanyCreateDto(
      companyName: _nameCtrl.text.trim(),
      companyCode: _codeCtrl.text.trim(),
      city: _cityCtrl.text.trim(),
      pinCode: _pinCtrl.text.trim(),
      pan: _panCtrl.text.trim(),
      ownerName: _ownerCtrl.text.trim(),
      mobileNo: _phoneCtrl.text.trim(),
      email: _emailCtrl.text.trim(),
      address: _addressCtrl.text.trim(),
      gstNo: _registrationType == RegistrationType.unregistered
          ? ''
          : _gstinCtrl.text.trim(),
      stateCode: _selectedState?.code ?? '',
      upiId: _upiIdCtrl.text.trim().isEmpty ? null : _upiIdCtrl.text.trim(),
      registrationType: _registrationType.value,
      businessType: _businessType,
    );

    final success = await ref
        .read(companyMasterControllerProvider.notifier)
        .saveCompany(dto);
    if (success && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text('Company saved successfully'),
          backgroundColor: AppTheme.statusSuccess,
        ),
      );
    }
  }

  Future<void> _confirmAndDeleteCompany(CompanyDto company) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete Company'),
        content: Text(
          'Are you sure you want to deactivate and delete "${company.companyName}"?\n\n'
          'It will be removed from your active workspaces.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              foregroundColor: Colors.white,
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    final ok = await ref
        .read(companyMasterControllerProvider.notifier)
        .deleteCurrentCompany();
    if (!mounted) return;
    if (ok) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('Company "${company.companyName}" deleted.'),
          backgroundColor: AppTheme.statusSuccess,
        ),
      );
      await ref.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
      if (mounted) {
        ref.read(authNotifierProvider.notifier).switchCompany();
      }
    }
  }

  Future<void> _exportCompanyZip(AuthorizedCompany company) async {
    if (_exportingCompanyId != null) return;
    setState(() => _exportingCompanyId = company.id);
    try {
      final savedLocation = await ref
          .read(companyBackupRepositoryProvider)
          .exportCompanyZip(
            companyId: company.id,
            companyName: company.companyName,
          );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Exported "${company.companyName}" ZIP backup: $savedLocation',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(
              e,
              fallback: 'Company ZIP backup export failed.',
            ).message,
          ),
        ),
      );
    } finally {
      if (mounted) {
        setState(() => _exportingCompanyId = null);
      }
    }
  }

  Future<void> _openRestoreCompanyDialog(AuthState authState) async {
    final activeCompany = authState.activeContext?.company;
    final companies = <AuthorizedCompany>[
      ...(authState.authorizedCompanies ?? const <AuthorizedCompany>[]),
    ];
    if (activeCompany != null &&
        !companies.any((c) => c.id == activeCompany.id)) {
      companies.insert(0, activeCompany);
    }

    final messenger = ScaffoldMessenger.maybeOf(context);
    final activeId = activeCompany?.id;

    final result = await showCompanyRestoreDialog(
      context,
      companies: companies,
      initialActiveCompanyId: activeId,
    );
    if (result == null) return;

    if (result.mode == CompanyRestoreMode.overwriteExisting &&
        activeId != null &&
        result.companyId == activeId) {
      await ref
          .read(authNotifierProvider.notifier)
          .reloadActiveCompanyAfterRestore(companyName: result.companyName);
    } else {
      await ref.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
    }

    messenger?.showSnackBar(
      SnackBar(
        backgroundColor: AppTheme.statusSuccess,
        content: Text(
          'Restored "${result.companyName}" (${result.totalRecordsRestored} records)',
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(companyMasterControllerProvider);
    final authState = ref.watch(authNotifierProvider);
    final role = (authState.user?.role ?? '').toLowerCase();
    final isSuperAdmin = role == 'superadmin';
    final isAdmin = role == 'admin';

    if (state.company != null && _populatedCompanyId != state.company!.id) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted) return;
        setState(() {
          _populateForm(state.company!);
        });
      });
    }

    // Layout constraints
    final screenWidth = MediaQuery.of(context).size.width;
    final isMobile = screenWidth < 768;

    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.keyS, control: true): () {
          if (!state.isLoading) _handleSave();
        },
        const SingleActivator(LogicalKeyboardKey.keyS, meta: true): () {
          if (!state.isLoading) _handleSave();
        },
        const SingleActivator(LogicalKeyboardKey.delete): () {
          if (!isTextInputFocused() &&
              isSuperAdmin &&
              state.company != null &&
              !state.isLoading) {
            _confirmAndDeleteCompany(state.company!);
          }
        },
      },
      child: Scaffold(
        backgroundColor: Theme.of(context).scaffoldBackgroundColor,
        body: Column(
          children: [
            // Clean, flat Page Header
            Builder(
              builder: (ctx) {
                final theme = Theme.of(ctx);
                final isDark = theme.brightness == Brightness.dark;
                final borderCol = isDark
                    ? AppTheme.darkBorder
                    : theme.dividerColor;
                final onSurface = theme.colorScheme.onSurface;
                final secondaryTxt =
                    theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary;
                final mutedTxt =
                    theme.textTheme.bodySmall?.color ?? AppTheme.textMuted;
                return Container(
                  width: double.infinity,
                  decoration: BoxDecoration(
                    color: theme.colorScheme.surface,
                    border: Border(bottom: BorderSide(color: borderCol)),
                  ),
                  padding: const EdgeInsets.symmetric(
                    horizontal: 24,
                    vertical: 14,
                  ),
                  child: Wrap(
                    spacing: 16,
                    runSpacing: 10,
                    alignment: WrapAlignment.spaceBetween,
                    crossAxisAlignment: WrapCrossAlignment.center,
                    children: [
                      Wrap(
                        spacing: 10,
                        runSpacing: 6,
                        crossAxisAlignment: WrapCrossAlignment.center,
                        children: [
                          Text(
                            ref.watch(appStringsProvider).companyMaster,
                            style: TextStyle(
                              fontSize: 18,
                              fontWeight: FontWeight.w700,
                              color: onSurface,
                            ),
                          ),
                          if ((state.company?.companyName ??
                                  authState
                                      .activeContext
                                      ?.company
                                      .companyName) !=
                              null)
                            Container(
                              padding: const EdgeInsets.symmetric(
                                horizontal: 10,
                                vertical: 4,
                              ),
                              decoration: BoxDecoration(
                                color: theme.scaffoldBackgroundColor,
                                borderRadius: BorderRadius.circular(20),
                                border: Border.all(color: borderCol),
                              ),
                              child: Text(
                                state.company?.companyName ??
                                    authState
                                        .activeContext!
                                        .company
                                        .companyName,
                                style: TextStyle(
                                  fontSize: 12,
                                  fontWeight: FontWeight.w600,
                                  color: secondaryTxt,
                                ),
                              ),
                            ),
                        ],
                      ),
                      Wrap(
                        spacing: 8,
                        runSpacing: 8,
                        crossAxisAlignment: WrapCrossAlignment.center,
                        children: [
                          if (isSuperAdmin)
                            OutlinedButton.icon(
                              key: const Key('company_screen_restore_button'),
                              style: OutlinedButton.styleFrom(
                                minimumSize: const Size(0, 38),
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 12,
                                  vertical: 8,
                                ),
                                side: BorderSide(color: borderCol),
                                shape: RoundedRectangleBorder(
                                  borderRadius: BorderRadius.circular(
                                    AppTheme.radiusButton,
                                  ),
                                ),
                              ),
                              onPressed: state.isLoading
                                  ? null
                                  : () => _openRestoreCompanyDialog(authState),
                              icon: const Icon(
                                Icons.restore_page_outlined,
                                size: 17,
                              ),
                              label: const Text('Restore Company (.zip)'),
                            ),
                          if (authState.activeContext != null)
                            _CompanyScreenSwitchAction(
                              authState: authState,
                              isLoading: state.isLoading,
                              onSelectCompany: (company) => ref
                                  .read(authNotifierProvider.notifier)
                                  .switchToCompany(company),
                              onOpenAllCompanies: () => ref
                                  .read(authNotifierProvider.notifier)
                                  .switchCompany(),
                            ),
                          if (isSuperAdmin && state.company != null)
                            Tooltip(
                              message: 'Delete Company (Delete)',
                              child: IconButton(
                                style: ButtonStyle(
                                  foregroundColor:
                                      WidgetStateProperty.resolveWith<Color>((
                                        states,
                                      ) {
                                        if (states.contains(
                                              WidgetState.hovered,
                                            ) ||
                                            states.contains(
                                              WidgetState.focused,
                                            )) {
                                          return AppTheme.statusError;
                                        }
                                        return mutedTxt;
                                      }),
                                ),
                                onPressed: state.isLoading
                                    ? null
                                    : () => _confirmAndDeleteCompany(
                                        state.company!,
                                      ),
                                icon: const Icon(
                                  PhosphorIconsRegular.trash,
                                  size: 20,
                                ),
                              ),
                            ),
                          ShortcutTooltip.fromId(
                            shortcutId: 'company.save',
                            fallbackLabel: 'Save',
                            child: ElevatedButton.icon(
                              onPressed: state.isLoading ? null : _handleSave,
                              icon: state.isLoading
                                  ? const SizedBox(
                                      width: 16,
                                      height: 16,
                                      child: CircularProgressIndicator(
                                        strokeWidth: 2,
                                        color: Colors.white,
                                      ),
                                    )
                                  : const Icon(
                                      PhosphorIconsRegular.floppyDisk,
                                      size: 18,
                                    ),
                              label: Text(ref.watch(appStringsProvider).save),
                              style: ElevatedButton.styleFrom(
                                backgroundColor: AppTheme.primaryBlue,
                                foregroundColor: Colors.white,
                                minimumSize: const Size(110, 38),
                                shape: RoundedRectangleBorder(
                                  borderRadius: BorderRadius.circular(
                                    AppTheme.radiusButton,
                                  ),
                                ),
                                elevation: 0,
                              ),
                            ),
                          ),
                        ],
                      ),
                    ],
                  ),
                );
              },
            ),
            Expanded(
              child: state.isLoading && _populatedCompanyId == null
                  ? const Center(child: CircularProgressIndicator())
                  : SingleChildScrollView(
                      padding: EdgeInsets.all(
                        isMobile ? 16 : AppTheme.pagePadding,
                      ),
                      child: Align(
                        alignment: Alignment.topCenter,
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(maxWidth: 800),
                          child: Form(
                            key: _formKey,
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.stretch,
                              children: [
                                if (state.error != null)
                                  Container(
                                    margin: const EdgeInsets.only(bottom: 16),
                                    padding: const EdgeInsets.all(12),
                                    decoration: BoxDecoration(
                                      color: AppTheme.statusError.withValues(
                                        alpha: 0.1,
                                      ),
                                      border: Border.all(
                                        color: AppTheme.statusError,
                                      ),
                                      borderRadius: BorderRadius.circular(
                                        AppTheme.radiusButton,
                                      ),
                                    ),
                                    child: Row(
                                      children: [
                                        const Icon(
                                          PhosphorIconsRegular.warningCircle,
                                          color: AppTheme.statusError,
                                        ),
                                        const SizedBox(width: 12),
                                        Expanded(
                                          child: Text(
                                            state.error!,
                                            style: const TextStyle(
                                              color: AppTheme.statusError,
                                            ),
                                          ),
                                        ),
                                      ],
                                    ),
                                  ),

                                _buildSectionHeader(
                                  'Basic Information',
                                  PhosphorIconsRegular.buildings,
                                ),
                                _buildCard([
                                  _buildTextField(
                                    _nameCtrl,
                                    'Company Name *',
                                    isRequired: true,
                                    autofocus: true,
                                  ),
                                  const SizedBox(height: 16),
                                  _buildTextField(
                                    _codeCtrl,
                                    'Company Code *',
                                    isRequired: true,
                                    maxLength: 20,
                                  ),
                                ]),

                                const SizedBox(height: 24),
                                _buildSectionHeader(
                                  'Contact & Address',
                                  PhosphorIconsRegular.mapPin,
                                ),
                                _buildCard([
                                  _buildTextField(
                                    _addressCtrl,
                                    'Address',
                                    maxLines: 2,
                                  ),
                                  const SizedBox(height: 16),
                                  isMobile
                                      ? Column(
                                          children: [
                                            _buildTextField(_cityCtrl, 'City'),
                                            const SizedBox(height: 16),
                                            _buildStateField(),
                                          ],
                                        )
                                      : Row(
                                          children: [
                                            Expanded(
                                              child: _buildTextField(
                                                _cityCtrl,
                                                'City',
                                              ),
                                            ),
                                            const SizedBox(width: 16),
                                            Expanded(child: _buildStateField()),
                                          ],
                                        ),
                                  const SizedBox(height: 16),
                                  isMobile
                                      ? Column(
                                          children: [
                                            _buildTextField(
                                              _pinCtrl,
                                              'PIN Code',
                                            ),
                                            const SizedBox(height: 16),
                                            _buildTextField(
                                              _phoneCtrl,
                                              'Phone',
                                            ),
                                          ],
                                        )
                                      : Row(
                                          children: [
                                            Expanded(
                                              child: _buildTextField(
                                                _pinCtrl,
                                                'PIN Code',
                                              ),
                                            ),
                                            const SizedBox(width: 16),
                                            Expanded(
                                              child: _buildTextField(
                                                _phoneCtrl,
                                                'Phone',
                                              ),
                                            ),
                                          ],
                                        ),
                                  const SizedBox(height: 16),
                                  _buildTextField(
                                    _emailCtrl,
                                    'Email',
                                    keyboardType: TextInputType.emailAddress,
                                  ),
                                  const SizedBox(height: 16),
                                  _buildTextField(_ownerCtrl, 'Owner Name'),
                                ]),

                                const SizedBox(height: 24),
                                _buildSectionHeader(
                                  'Tax & Statutory',
                                  PhosphorIconsRegular.fileText,
                                ),
                                _buildCard([
                                  _buildTextField(
                                    _panCtrl,
                                    'PAN',
                                    maxLength: 10,
                                  ),
                                  const SizedBox(height: 16),
                                  Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text(
                                        'Business Constitution / Type',
                                        style: TextStyle(
                                          fontSize: 13,
                                          fontWeight: FontWeight.w500,
                                          color:
                                              Theme.of(context)
                                                  .textTheme
                                                  .bodyMedium
                                                  ?.color ??
                                              AppTheme.textSecondary,
                                        ),
                                      ),
                                      const SizedBox(height: 6),
                                      Container(
                                        decoration: BoxDecoration(
                                          border: Border.all(
                                            color:
                                                Theme.of(context).brightness ==
                                                    Brightness.dark
                                                ? AppTheme.darkBorder
                                                : Theme.of(context)
                                                      .dividerColor,
                                          ),
                                          borderRadius: BorderRadius.circular(
                                            AppTheme.radiusButton,
                                          ),
                                        ),
                                        child: DropdownButtonHideUnderline(
                                          child: DropdownButton<String>(
                                            value: _businessType,
                                            isExpanded: true,
                                            padding: const EdgeInsets.symmetric(
                                              horizontal: 12,
                                            ),
                                            items: CompanyBusinessTypes.options
                                                .map((opt) {
                                                  return DropdownMenuItem<
                                                    String
                                                  >(
                                                    value: opt.key,
                                                    child: Text(
                                                      opt.value,
                                                      style: const TextStyle(
                                                        fontSize: 14,
                                                      ),
                                                    ),
                                                  );
                                                })
                                                .toList(),
                                            onChanged: (val) {
                                              if (val != null) {
                                                setState(
                                                  () => _businessType = val,
                                                );
                                              }
                                            },
                                          ),
                                        ),
                                      ),
                                      const SizedBox(height: 4),
                                      Text(
                                        CompanyBusinessTypes.isPartnershipOrLlp(
                                              _businessType,
                                            )
                                            ? 'Includes Partner Drawings & Partner Remuneration groups.'
                                            : 'Uses standard 17 Main Account Groups (Partnership groups hidden).',
                                        style: TextStyle(
                                          fontSize: 11.5,
                                          color:
                                              Theme.of(context)
                                                  .textTheme
                                                  .bodySmall
                                                  ?.color ??
                                              AppTheme.textMuted,
                                        ),
                                      ),
                                    ],
                                  ),
                                  const SizedBox(height: 16),
                                  Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text(
                                        'Registration Type',
                                        style: TextStyle(
                                          fontSize: 13,
                                          fontWeight: FontWeight.w500,
                                          color:
                                              Theme.of(context)
                                                  .textTheme
                                                  .bodyMedium
                                                  ?.color ??
                                              AppTheme.textSecondary,
                                        ),
                                      ),
                                      const SizedBox(height: 6),
                                      Container(
                                        decoration: BoxDecoration(
                                          border: Border.all(
                                            color:
                                                Theme.of(context).brightness ==
                                                    Brightness.dark
                                                ? AppTheme.darkBorder
                                                : Theme.of(context)
                                                      .dividerColor,
                                          ),
                                          borderRadius: BorderRadius.circular(
                                            AppTheme.radiusButton,
                                          ),
                                        ),
                                        child: DropdownButtonHideUnderline(
                                          child:
                                              DropdownButton<RegistrationType>(
                                                value: _registrationType,
                                                isExpanded: true,
                                                padding:
                                                    const EdgeInsets.symmetric(
                                                      horizontal: 12,
                                                    ),
                                                items: RegistrationType.values
                                                    .map((type) {
                                                      return DropdownMenuItem(
                                                        value: type,
                                                        child: Text(
                                                          type.label,
                                                          style:
                                                              const TextStyle(
                                                                fontSize: 14,
                                                              ),
                                                        ),
                                                      );
                                                    })
                                                    .toList(),
                                                onChanged: (val) {
                                                  if (val != null) {
                                                    setState(
                                                      () => _registrationType =
                                                          val,
                                                    );
                                                  }
                                                },
                                              ),
                                        ),
                                      ),
                                    ],
                                  ),
                                  const SizedBox(height: 16),
                                  if (_registrationType !=
                                      RegistrationType.unregistered)
                                    _buildTextField(
                                      _gstinCtrl,
                                      'GSTIN',
                                      onChanged: (val) {
                                        final matched = resolveIndianGstState(
                                          gstin: val,
                                        );
                                        if (matched != null &&
                                            matched.code !=
                                                _selectedState?.code) {
                                          setState(
                                            () => _selectedState = matched,
                                          );
                                        }
                                      },
                                    )
                                  else
                                    Container(
                                      width: double.infinity,
                                      padding: const EdgeInsets.all(12),
                                      decoration: BoxDecoration(
                                        color: AppTheme.primaryBlue.withValues(
                                          alpha: 0.08,
                                        ),
                                        borderRadius: BorderRadius.circular(8),
                                      ),
                                      child: const Text(
                                        'Non-GST mode active - all GST & tax fields are hidden across the app. Switch to GST Registered anytime in Company Settings when you obtain a GSTIN.',
                                      ),
                                    ),
                                  const SizedBox(height: 16),
                                  _buildTextField(
                                    _upiIdCtrl,
                                    'UPI ID (e.g. demotraders@upi)',
                                  ),
                                ]),
                                const SizedBox(height: 24),

                                // 4. Financial Years Management
                                _buildSectionHeader(
                                  'Financial Years',
                                  Icons.calendar_month_outlined,
                                ),
                                const FinancialYearsSection(),

                                if (isSuperAdmin || isAdmin) ...[
                                  const SizedBox(height: 24),
                                  _buildSectionHeader(
                                    'Portable Company Backups (.zip)',
                                    Icons.folder_zip_outlined,
                                  ),
                                  _buildPortableBackupsCard(
                                    authState: authState,
                                    activeCompany: state.company,
                                    isSuperAdmin: isSuperAdmin,
                                    isAdmin: isAdmin,
                                  ),
                                ],

                                const SizedBox(height: 32),
                              ],
                            ),
                          ),
                        ),
                      ),
                    ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildPortableBackupsCard({
    required AuthState authState,
    required CompanyDto? activeCompany,
    required bool isSuperAdmin,
    required bool isAdmin,
  }) {
    final activeId = authState.activeContext?.company.id ?? activeCompany?.id;
    final companies = <AuthorizedCompany>[
      ...(authState.authorizedCompanies ?? const <AuthorizedCompany>[]),
    ];
    if (companies.isEmpty && activeCompany != null) {
      companies.add(
        AuthorizedCompany(
          id: activeCompany.id,
          companyName: activeCompany.companyName,
        ),
      );
    } else if (companies.isEmpty && authState.activeContext != null) {
      companies.add(authState.activeContext!.company);
    }

    return _buildCard([
      Text(
        'Export an encrypted-secret-free portable ZIP snapshot per company (data + SHA-256 manifest).',
        style: TextStyle(
          fontSize: 13,
          color:
              Theme.of(context).textTheme.bodyMedium?.color ??
              AppTheme.textSecondary,
        ),
      ),
      const SizedBox(height: 12),
      if (companies.isEmpty)
        Text(
          'No authorized companies available for backup.',
          style: TextStyle(
            fontSize: 13,
            color:
                Theme.of(context).textTheme.bodySmall?.color ??
                AppTheme.textMuted,
          ),
        )
      else
        for (int i = 0; i < companies.length; i++) ...[
          if (i > 0) const Divider(height: 16),
          _buildCompanyBackupRow(
            company: companies[i],
            isActiveCompany: companies[i].id == activeId,
            canExport: isSuperAdmin || (isAdmin && companies[i].id == activeId),
          ),
        ],
    ]);
  }

  Widget _buildCompanyBackupRow({
    required AuthorizedCompany company,
    required bool isActiveCompany,
    required bool canExport,
  }) {
    final isExportingThis = _exportingCompanyId == company.id;
    final theme = Theme.of(context);
    final secondaryTxt =
        theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary;
    return Row(
      children: [
        Container(
          width: 34,
          height: 34,
          decoration: BoxDecoration(
            color: isActiveCompany
                ? AppTheme.primaryBlue.withValues(alpha: 0.12)
                : theme.scaffoldBackgroundColor,
            borderRadius: BorderRadius.circular(8),
          ),
          alignment: Alignment.center,
          child: Icon(
            PhosphorIconsRegular.buildings,
            size: 18,
            color: isActiveCompany ? AppTheme.primaryBlue : secondaryTxt,
          ),
        ),
        const SizedBox(width: 12),
        Expanded(
          child: Row(
            children: [
              Flexible(
                child: Text(
                  company.companyName,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 14,
                    fontWeight: FontWeight.w600,
                    color: theme.colorScheme.onSurface,
                  ),
                ),
              ),
              if (isActiveCompany) ...[
                const SizedBox(width: 8),
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 2,
                  ),
                  decoration: BoxDecoration(
                    color: AppTheme.statusSuccess.withValues(alpha: 0.12),
                    borderRadius: BorderRadius.circular(12),
                  ),
                  child: const Text(
                    'Active',
                    style: TextStyle(
                      fontSize: 11,
                      fontWeight: FontWeight.w700,
                      color: AppTheme.statusSuccess,
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
        if (canExport) ...[
          const SizedBox(width: 12),
          OutlinedButton.icon(
            key: Key('company_backup_zip_btn_${company.id}'),
            onPressed: _exportingCompanyId != null
                ? null
                : () => _exportCompanyZip(company),
            icon: isExportingThis
                ? const SizedBox(
                    width: 15,
                    height: 15,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  )
                : const Icon(Icons.archive_outlined, size: 17),
            label: Text(isExportingThis ? 'Exporting...' : 'Backup (.zip)'),
          ),
        ],
      ],
    );
  }

  Widget _buildSectionHeader(String title, IconData icon) {
    return Padding(
      padding: const EdgeInsets.only(bottom: 12, left: 4),
      child: Row(
        children: [
          Icon(icon, size: 20, color: AppTheme.primaryBlue),
          const SizedBox(width: 8),
          Text(
            title,
            style: TextStyle(
              fontSize: 16,
              fontWeight: FontWeight.w600,
              color: Theme.of(context).colorScheme.onSurface,
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildCard(List<Widget> children) {
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    final borderCol = isDark ? AppTheme.darkBorder : theme.dividerColor;
    return Container(
      padding: const EdgeInsets.all(AppTheme.cardPadding),
      decoration: BoxDecoration(
        color: theme.colorScheme.surface,
        borderRadius: BorderRadius.circular(AppTheme.radiusCard),
        border: Border.all(color: borderCol.withValues(alpha: 0.7)),
        boxShadow: const [
          BoxShadow(
            color: Color(0x050F172A),
            blurRadius: 4,
            offset: Offset(0, 2),
          ),
        ],
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: children,
      ),
    );
  }

  Widget _buildStateField() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          'State & Code',
          style: TextStyle(
            fontSize: 13,
            fontWeight: FontWeight.w500,
            color:
                Theme.of(context).textTheme.bodyMedium?.color ??
                AppTheme.textSecondary,
          ),
        ),
        const SizedBox(height: 6),
        IndianStateDropdown(
          value: _selectedState,
          label: '',
          hintText: 'Search state or code (e.g. 24)...',
          onChanged: (s) => setState(() => _selectedState = s),
        ),
      ],
    );
  }

  Widget _buildTextField(
    TextEditingController controller,
    String label, {
    bool isRequired = false,
    bool autofocus = false,
    int? maxLines = 1,
    int? maxLength,
    TextInputType? keyboardType,
    ValueChanged<String>? onChanged,
  }) {
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    final borderCol = isDark ? const Color(0xFF334155) : AppTheme.borderColor;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            Text(
              label,
              style: TextStyle(
                fontSize: 13,
                fontWeight: FontWeight.w500,
                color:
                    theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary,
              ),
            ),
          ],
        ),
        const SizedBox(height: 6),
        TextFormField(
          controller: controller,
          autofocus: autofocus,
          maxLines: maxLines,
          maxLength: maxLength,
          keyboardType: keyboardType,
          onChanged: onChanged,
          style: TextStyle(fontSize: 14, color: theme.colorScheme.onSurface),
          decoration: InputDecoration(
            counterText: '',
            isDense: true,
            contentPadding: const EdgeInsets.symmetric(
              horizontal: 12,
              vertical: 12,
            ),
            enabledBorder: OutlineInputBorder(
              borderSide: BorderSide(color: borderCol),
              borderRadius: BorderRadius.circular(AppTheme.radiusButton),
            ),
            focusedBorder: OutlineInputBorder(
              borderSide: const BorderSide(
                color: AppTheme.primaryBlue,
                width: 2,
              ),
              borderRadius: BorderRadius.circular(AppTheme.radiusButton),
            ),
            errorBorder: OutlineInputBorder(
              borderSide: const BorderSide(color: AppTheme.statusError),
              borderRadius: BorderRadius.circular(AppTheme.radiusButton),
            ),
            focusedErrorBorder: OutlineInputBorder(
              borderSide: const BorderSide(
                color: AppTheme.statusError,
                width: 2,
              ),
              borderRadius: BorderRadius.circular(AppTheme.radiusButton),
            ),
          ),
          validator: (value) {
            if (isRequired && (value == null || value.trim().isEmpty)) {
              return 'This field is required';
            }
            return null;
          },
        ),
      ],
    );
  }
}

class _CompanyScreenSwitchAction extends StatelessWidget {
  const _CompanyScreenSwitchAction({
    required this.authState,
    required this.isLoading,
    required this.onSelectCompany,
    required this.onOpenAllCompanies,
  });

  final AuthState authState;
  final bool isLoading;
  final ValueChanged<AuthorizedCompany> onSelectCompany;
  final VoidCallback onOpenAllCompanies;

  @override
  Widget build(BuildContext context) {
    final companies =
        authState.authorizedCompanies ?? const <AuthorizedCompany>[];
    final activeId = authState.activeContext?.company.id;

    if (companies.length > 1) {
      return PopupMenuButton<int>(
        key: const Key('company_screen_switch_button'),
        tooltip: 'Switch Company',
        enabled: !isLoading,
        onSelected: (value) {
          if (value == -1) {
            onOpenAllCompanies();
            return;
          }
          if (value == activeId) return;
          final target = companies.where((c) => c.id == value).firstOrNull;
          if (target != null) {
            onSelectCompany(target);
          }
        },
        itemBuilder: (ctx) => [
          for (final company in companies)
            PopupMenuItem<int>(
              value: company.id,
              child: Row(
                children: [
                  Icon(
                    company.id == activeId
                        ? Icons.check_circle
                        : Icons.business_outlined,
                    size: 16,
                    color: company.id == activeId
                        ? AppTheme.statusSuccess
                        : (Theme.of(context).textTheme.bodySmall?.color ??
                              AppTheme.textSecondary),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      company.companyName,
                      overflow: TextOverflow.ellipsis,
                      style: TextStyle(
                        fontSize: 13,
                        fontWeight: company.id == activeId
                            ? FontWeight.w700
                            : FontWeight.w500,
                      ),
                    ),
                  ),
                ],
              ),
            ),
          const PopupMenuDivider(),
          const PopupMenuItem<int>(
            value: -1,
            child: Row(
              children: [
                Icon(
                  Icons.apps_outlined,
                  size: 16,
                  color: AppTheme.primaryBlue,
                ),
                SizedBox(width: 8),
                Expanded(
                  child: Text(
                    'All Companies...',
                    overflow: TextOverflow.ellipsis,
                    style: TextStyle(
                      fontSize: 13,
                      fontWeight: FontWeight.w600,
                      color: AppTheme.primaryBlue,
                    ),
                  ),
                ),
              ],
            ),
          ),
        ],
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 10),
          child: Builder(
            builder: (ctx) {
              final theme = Theme.of(ctx);
              final isDark = theme.brightness == Brightness.dark;
              final borderCol = isDark
                  ? AppTheme.darkBorder
                  : theme.dividerColor;
              return Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 6,
                ),
                decoration: BoxDecoration(
                  color: theme.scaffoldBackgroundColor,
                  borderRadius: BorderRadius.circular(AppTheme.radiusButton),
                  border: Border.all(color: borderCol),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Icon(
                      Icons.swap_horiz,
                      size: 16,
                      color: AppTheme.primaryBlue,
                    ),
                    const SizedBox(width: 6),
                    withAppStrings(
                      ctx,
                      (s) => Text(
                        s.switchCompany,
                        style: TextStyle(
                          fontSize: 13,
                          fontWeight: FontWeight.w600,
                          color: theme.colorScheme.onSurface,
                        ),
                      ),
                    ),
                    const SizedBox(width: 2),
                    Icon(
                      Icons.arrow_drop_down,
                      size: 18,
                      color:
                          theme.textTheme.bodyMedium?.color ??
                          AppTheme.textSecondary,
                    ),
                  ],
                ),
              );
            },
          ),
        ),
      );
    }

    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 10),
      child: OutlinedButton.icon(
        key: const Key('company_screen_switch_button'),
        onPressed: isLoading ? null : onOpenAllCompanies,
        icon: const Icon(Icons.swap_horiz, size: 16),
        label: const Text('Switch Company'),
      ),
    );
  }
}
