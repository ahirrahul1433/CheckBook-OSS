import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/widgets/checkbook_loading.dart';
import 'package:checkbook/core/widgets/dual_axis_scroll_view.dart';
import 'package:checkbook/core/widgets/indian_state_dropdown.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/auth/presentation/login_screen.dart';
import 'package:checkbook/features/import/presentation/bulk_import_dialog.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeUnauthNotifier extends AuthNotifier {
  @override
  AuthState build() => const AuthState(status: AuthStatus.unauthenticated);
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v1.6-U7 UI/UX Polish', () {
    testWidgets('CheckBookLoadingView renders cleanly in Light & Dark themes',
        (tester) async {
      for (final mode in [ThemeMode.light, ThemeMode.dark]) {
        await tester.pumpWidget(
          MaterialApp(
            theme: AppTheme.lightTheme,
            darkTheme: AppTheme.darkTheme,
            themeMode: mode,
            home: const Scaffold(
              body: CheckBookLoadingView(
                message: 'Loading ledgers...',
                progress: 0.45,
              ),
            ),
          ),
        );
        await tester.pump();

        expect(find.text('Loading ledgers...'), findsOneWidget);
        expect(find.byType(CircularProgressIndicator), findsOneWidget);
        expect(find.byType(LinearProgressIndicator), findsOneWidget);
        expect(tester.takeException(), isNull);
      }
    });

    testWidgets(
        'DualAxisScrollView renders without ScrollController attachment errors',
        (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: AppTheme.lightTheme,
          home: Scaffold(
            body: DualAxisScrollView(
              maxHeight: 260,
              child: DataTable(
                columns: const [
                  DataColumn(label: Text('Col 1')),
                  DataColumn(label: Text('Col 2')),
                  DataColumn(label: Text('Col 3')),
                  DataColumn(label: Text('Col 4')),
                ],
                rows: List.generate(
                  20,
                  (i) => DataRow(
                    cells: [
                      DataCell(SizedBox(width: 240, child: Text('Row $i'))),
                      DataCell(SizedBox(width: 240, child: Text('Val $i'))),
                      DataCell(SizedBox(width: 240, child: Text('Extra $i'))),
                      DataCell(SizedBox(width: 240, child: Text('End $i'))),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(Scrollbar), findsNWidgets(2));
      expect(find.text('Row 0'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });

    testWidgets('BulkImportDialog opens as windowed Dialog (not fullscreen)',
        (tester) async {
      tester.view.physicalSize = const Size(1400, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      await tester.pumpWidget(
        ProviderScope(
          child: MaterialApp(
            theme: AppTheme.darkTheme,
            home: Builder(
              builder: (context) => Scaffold(
                body: ElevatedButton(
                  onPressed: () => showBulkImportDialog(
                    context,
                    entityType: 'Party',
                  ),
                  child: const Text('Open Bulk Import'),
                ),
              ),
            ),
          ),
        ),
      );

      await tester.tap(find.text('Open Bulk Import'));
      await tester.pumpAndSettle();

      expect(find.byType(Dialog), findsOneWidget);
      expect(find.text('Smart Bulk Import — Partys'), findsOneWidget);

      final modalBox = tester.getSize(find.byType(ClipRRect).first);
      expect(modalBox.width, lessThanOrEqualTo(1180));
      expect(modalBox.height, lessThanOrEqualTo(820));
      expect(tester.takeException(), isNull);
    });

    testWidgets(
        'Dark Mode uses dark surface on LoginScreen card and IndianStateDropdown popup',
        (tester) async {
      FlutterSecureStorage.setMockInitialValues({});
      tester.view.physicalSize = const Size(1280, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_FakeUnauthNotifier.new),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            darkTheme: AppTheme.darkTheme,
            themeMode: ThemeMode.dark,
            home: const LoginScreen(),
          ),
        ),
      );
      await tester.pumpAndSettle();

      final card = tester.widget<Card>(find.byType(Card).first);
      expect(card.color, AppTheme.darkCardBg);
      expect(tester.takeException(), isNull);
    });

    testWidgets('IndianStateDropdown popup uses dark surface in Dark Mode',
        (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: AppTheme.lightTheme,
          darkTheme: AppTheme.darkTheme,
          themeMode: ThemeMode.dark,
          home: Scaffold(
            body: Padding(
              padding: const EdgeInsets.all(24),
              child: IndianStateDropdown(
                value: null,
                onChanged: (_) {},
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.byType(IndianStateDropdown));
      await tester.pumpAndSettle();

      final popupFinder = find.byWidgetPredicate(
        (w) => w is Material && w.elevation == 6,
      );
      expect(popupFinder, findsOneWidget);
      final popupMaterial = tester.widget<Material>(popupFinder);
      expect(popupMaterial.color, isNot(Colors.white));
      expect(popupMaterial.color, isNot(AppTheme.bgCard));
      expect(tester.takeException(), isNull);
    });
  });
}
