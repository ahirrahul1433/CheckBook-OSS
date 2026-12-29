import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/ai/data/ai_repository.dart';
import 'package:checkbook/features/ai/domain/ai_models.dart';
import 'package:checkbook/features/ai/presentation/ai_copilot_dialog.dart';
import 'package:checkbook/features/ai/presentation/ai_inbox_screen.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_screen.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAiRepository extends AiRepository {
  _FakeAiRepository() : super(Dio());

  @override
  Future<AiAskResponseDto> askCopilot(String question,
      {String? language}) async {
    return AiAskResponseDto(
      answer: 'Today sales are 15000.00.',
      groundedFactsJson: '{"todaysSales":15000}',
      providerUsed: 'Deterministic',
      citations: const ['IDashboardService.GetDashboardInitAsync'],
      verifiedLinks: const [
        AiVerificationLinkDto(
          label: 'Verify Sales Summary',
          routeKey: 'reports:sales',
        ),
      ],
    );
  }
}

void main() {
  group('Sprint 1B AI Agents UI', () {
    testWidgets('AiInboxScreen renders Upload Bank Statement (CSV/PDF) button',
        (tester) async {
      tester.view.physicalSize = const Size(1400, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            aiDraftsProvider(1).overrideWith((ref) async => const []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: AiInboxScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Upload Bank Statement (CSV/PDF)'), findsOneWidget);
    });

    testWidgets(
        'DashboardScreen renders AI Guardian card with alerts and all-clear state',
        (tester) async {
      tester.view.physicalSize = const Size(1600, 1200);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final emptyInit = DashboardInitDto.fromJson(const {});
      final emptyWidgets = DashboardWidgetsDto.fromJson(const {});

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            dashboardInitProvider.overrideWith((ref) async => emptyInit),
            dashboardWidgetsProvider.overrideWith((ref) async => emptyWidgets),
            dashboardTrendProvider('Monthly')
                .overrideWith((ref) async => const []),
            aiAnomaliesProvider.overrideWith((ref) async => const [
                  AiAnomalyAlertDto(
                    severity: 'High',
                    category: 'DuplicatePurchase',
                    title: 'Potential duplicate purchase: Khodiyar Oil Mill',
                    description: 'Bills PUR-001 and PUR-002 both total 25,000.',
                    targetRoute: 'purchases',
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: DashboardScreen()),
          ),
        ),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 200));

      expect(find.text('AI Guardian'), findsOneWidget);
      expect(find.text('Run Health & Anomaly Scan'), findsOneWidget);
      await tester.tap(find.text('Run Health & Anomaly Scan'));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 200));

      expect(find.text('High'), findsOneWidget);
      expect(find.text('Potential duplicate purchase: Khodiyar Oil Mill'),
          findsOneWidget);

      // Verify empty state shows All clear after clicking Run Health & Anomaly Scan
      await tester.pumpWidget(
        ProviderScope(
          key: const ValueKey('all-clear'),
          overrides: [
            dashboardInitProvider.overrideWith((ref) async => emptyInit),
            dashboardWidgetsProvider.overrideWith((ref) async => emptyWidgets),
            dashboardTrendProvider('Monthly')
                .overrideWith((ref) async => const []),
            aiAnomaliesProvider.overrideWith((ref) async => const []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: DashboardScreen()),
          ),
        ),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 200));
      await tester.tap(find.text('Run Health & Anomaly Scan'));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 200));

      expect(find.text('All clear — no anomalies detected'), findsOneWidget);
    });

    testWidgets(
        'AiCopilotDialog renders clickable CheckBook Assure verifiedLinks chips',
        (tester) async {
      tester.view.physicalSize = const Size(1400, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      String? navigatedRoute;

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            aiRepositoryProvider.overrideWithValue(_FakeAiRepository()),
            aiInsightsProvider.overrideWith(
              (ref) async => AiInsightsResponseDto(
                insights: const [],
                pendingDraftsCount: 0,
                generatedAtUtc: DateTime.utc(2026, 12, 1),
              ),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: AiCopilotDialog(
                onNavigate: (routeKey) => navigatedRoute = routeKey,
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.enterText(
          find.byType(TextField).first, 'What are today sales?');
      await tester.tap(find.text('Ask'));
      await tester.pumpAndSettle();

      expect(find.text('CheckBook Assure — Verify in Ledger'), findsOneWidget);
      expect(find.text('Verify Sales Summary'), findsOneWidget);

      await tester.tap(find.text('Verify Sales Summary'));
      await tester.pumpAndSettle();

      expect(navigatedRoute, 'reports:sales');
    });
  });
}
