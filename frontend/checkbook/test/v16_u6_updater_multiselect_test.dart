import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/services/app_update_service.dart';
import 'package:checkbook/core/widgets/list_action_toolbar.dart';
import 'package:checkbook/features/company/presentation/widgets/company_switching_view.dart';
import 'package:checkbook/features/parties/data/party_repository.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_master_screen.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakePartyRepo implements PartyRepository {
  final List<int> deletedIds = [];
  bool bulkDeleteCalled = false;

  @override
  Future<void> deleteParty(int id) async {
    deletedIds.add(id);
  }

  @override
  Future<({int deletedCount, int failedCount})> bulkDeleteParties(
    List<int> ids,
  ) async {
    bulkDeleteCalled = true;
    deletedIds.addAll(ids);
    return (deletedCount: ids.length, failedCount: 0);
  }

  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v1.6-U6 Direct Updater, Branded Startup & Multi-Select', () {
    test('AppUpdateInfo.fromJson parses directDownloadAvailable', () {
      final withDirect = AppUpdateInfo.fromJson({
        'latestVersion': '1.6.4',
        'buildNumber': 164,
        'minSupportedVersion': '1.6.0',
        'releaseNotes': 'Direct update',
        'windowsDownloadUrl': 'https://example.com',
        'directDownloadAvailable': true,
      });
      final withoutDirect = AppUpdateInfo.fromJson({
        'latestVersion': '1.6.4',
        'buildNumber': 164,
      });

      expect(withDirect.directDownloadAvailable, isTrue);
      expect(withoutDirect.directDownloadAvailable, isFalse);
    });

    testWidgets('CompanySwitchingView renders cleanly in Light and Dark themes',
        (tester) async {
      for (final mode in [ThemeMode.light, ThemeMode.dark]) {
        await tester.pumpWidget(
          ProviderScope(
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              darkTheme: AppTheme.darkTheme,
              themeMode: mode,
              home: const Scaffold(
                body: CompanySwitchingView(
                  targetName: 'Demo Traders',
                  isInitialOpen: true,
                ),
              ),
            ),
          ),
        );
        await tester.pump();

        expect(find.text('CHECKBOOK ERP'), findsOneWidget);
        expect(find.text('DT'), findsOneWidget);
        expect(find.text('Starting Demo Traders...'), findsOneWidget);
        expect(find.byType(LinearProgressIndicator), findsOneWidget);
        expect(tester.takeException(), isNull);
      }
    });

    testWidgets(
        'ListActionToolbar shows Selected: <Name> for 1 and <N> selected for multiple',
        (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: AppTheme.darkTheme,
          home: const Scaffold(
            body: Column(
              children: [
                ListActionToolbar(
                  selectedCount: 1,
                  selectedSummary: 'Alpha Traders',
                  actions: [],
                ),
                ListActionToolbar(
                  selectedCount: 3,
                  actions: [],
                ),
              ],
            ),
          ),
        ),
      );
      await tester.pump();

      expect(find.text('Selected: Alpha Traders'), findsOneWidget);
      expect(find.text('3 selected'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });

    testWidgets(
        'PartyMasterScreen supports Select All, cursor-aware Edit, and bulk Delete',
        (tester) async {
      tester.view.physicalSize = const Size(1400, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      final fakeRepo = _FakePartyRepo();
      final sampleParties = [
        PartyDto(
          id: 1,
          companyId: 1,
          accountId: 11,
          partyName: 'Alpha Traders',
          partyType: 'Customer',
          mobileNo: '9876543210',
          gstin: '',
          registrationType: 0,
          creditDays: 30,
          openingBalance: 0,
          accountGroup: 'Sundry Debtors',
        ),
        PartyDto(
          id: 2,
          companyId: 1,
          accountId: 12,
          partyName: 'Beta Distributors',
          partyType: 'Customer',
          mobileNo: '9876543211',
          gstin: '',
          registrationType: 0,
          creditDays: 30,
          openingBalance: 0,
          accountGroup: 'Sundry Debtors',
        ),
      ];

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            partyRepositoryProvider.overrideWithValue(fakeRepo),
            partiesListProvider.overrideWith((ref) async => sampleParties),
            accountGroupsListProvider.overrideWith((ref) async => const []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: PartyMasterScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Click header Select All checkbox (first Checkbox in DataTable)
      final checkboxes = find.byType(Checkbox);
      expect(checkboxes, findsNWidgets(3)); // 1 header + 2 rows
      await tester.tap(checkboxes.first);
      await tester.pumpAndSettle();

      expect(find.text('2 selected'), findsOneWidget);

      // Click Beta Distributors row so it becomes active cursor row, then Edit
      await tester.tap(find.text('Beta Distributors'));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Edit'));
      await tester.pumpAndSettle();
      expect(find.text('Beta Distributors'), findsWidgets);

      // Close edit dialog
      await tester.tap(find.text('Cancel'));
      await tester.pumpAndSettle();

      // Re-select all and test bulk Delete
      await tester.tap(checkboxes.first);
      await tester.pumpAndSettle();
      expect(find.text('2 selected'), findsOneWidget);

      await tester.tap(find.text('Delete'));
      await tester.pumpAndSettle();

      expect(find.text('Delete 2 selected items?'), findsOneWidget);
      await tester.tap(find.widgetWithText(ElevatedButton, 'Delete'));
      await tester.pumpAndSettle();

      expect(fakeRepo.bulkDeleteCalled, isTrue);
      expect(fakeRepo.deletedIds, containsAll([1, 2]));
      expect(find.text('Deleted 2 selected items.'), findsOneWidget);
    });
  });
}
