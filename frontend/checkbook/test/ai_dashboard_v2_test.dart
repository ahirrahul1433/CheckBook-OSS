import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/ai/domain/ai_models.dart';
import 'package:checkbook/features/ai/presentation/ai_inbox_screen.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/ai/presentation/ai_settings_screen.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('DTO JSON Parsing', () {
    test('DashboardWidgetsDto parses all V2 widget fields cleanly', () {
      final dto = DashboardWidgetsDto.fromJson({
        'recentTransactions': [
          {
            'date': '2026-11-30T00:00:00Z',
            'voucherNo': 'INV-101',
            'type': 'Sales',
            'narration': 'Patel Traders',
            'amount': 15000.50,
            'status': 'Posted',
          }
        ],
        'topCustomers': [
          {'partyId': 7, 'partyName': 'Patel Traders', 'totalSales': 85000}
        ],
        'fastMovingProducts': [
          {'productId': 3, 'productName': 'Groundnut Oil 5L', 'quantitySold': 42}
        ],
        'receivableAgeing': {
          'bucket0To30': 25000,
          'bucket31To60': 10000,
          'bucket61To90': 5000,
          'bucket90Plus': 2000,
        },
        'payableAgeing': {
          'bucket0To30': 12000,
          'bucket31To60': 3000,
          'bucket61To90': 0,
          'bucket90Plus': 0,
        },
      });

      expect(dto.recentTransactions.length, 1);
      expect(dto.recentTransactions.first.voucherNo, 'INV-101');
      expect(dto.recentTransactions.first.amount, 15000.50);
      expect(dto.topCustomers.first.partyName, 'Patel Traders');
      expect(dto.fastMovingProducts.first.quantitySold, 42);
      expect(dto.receivableAgeing.bucket0To30, 25000);
      expect(dto.receivableAgeing.bucket90Plus, 2000);
      expect(dto.payableAgeing.bucket31To60, 3000);
    });

    test('AiDraftSuggestionDto parses draft suggestion fields', () {
      final dto = AiDraftSuggestionDto.fromJson({
        'id': 42,
        'sourceType': 1,
        'targetType': 1,
        'status': 1,
        'sourceHash': 'abc123',
        'externalReference': 'UTR456789',
        'sourcePreview': 'INR 15000 credited',
        'summary': 'Receipt ₹15,000.00 from Patel Traders',
        'payloadJson': '{"amount":15000}',
        'confidenceScore': 0.92,
        'wasEdited': false,
        'createdAt': '2026-11-30T10:00:00Z',
      });

      expect(dto.id, 42);
      expect(dto.sourceTypeLabel, 'Bank SMS');
      expect(dto.targetTypeLabel, 'Receipt Voucher');
      expect(dto.externalReference, 'UTR456789');
      expect(dto.confidenceScore, 0.92);
    });

    test('CompanyAiSettingsDto parses masked BYOK settings', () {
      final dto = CompanyAiSettingsDto.fromJson({
        'primaryProvider': 3,
        'allowExternalProvider': true,
        'hasApiKey': true,
        'apiKeyMask': 'key-••••1234',
        'modelName': 'grok-3-mini',
        'customEndpointUrl': 'https://api.x.ai/v1/chat/completions',
      });

      expect(dto.primaryProvider, AiProviderType.openAiCompatible);
      expect(dto.allowExternalProvider, isTrue);
      expect(dto.hasApiKey, isTrue);
      expect(dto.apiKeyMask, 'key-••••1234');
      expect(dto.modelName, 'grok-3-mini');
    });
  });

  group('AI Screens Widget Rendering', () {
    testWidgets('AiInboxScreen renders draft cards and actions',
        (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      final sampleDraft = AiDraftSuggestionDto(
        id: 10,
        sourceType: 1,
        targetType: 1,
        status: 1,
        sourceHash: 'hash10',
        externalReference: 'UTR998877',
        sourcePreview: 'INR 12,500 credited via UTR998877',
        summary: 'Receipt ₹12,500.00 from Patel Traders',
        payloadJson: '{"amount":12500}',
        confidenceScore: 0.95,
        wasEdited: false,
        createdAt: DateTime.utc(2026, 11, 30),
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            aiDraftsProvider(1).overrideWith((ref) async => [sampleDraft]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: AiInboxScreen()),
          ),
        ),
      );

      await tester.pumpAndSettle();

      expect(find.text('AI Draft Inbox'), findsOneWidget);
      expect(find.text('Test Bank SMS / Order Text'), findsOneWidget);
      expect(find.text('Receipt ₹12,500.00 from Patel Traders'), findsOneWidget);
      expect(find.text('95% confidence'), findsOneWidget);
      expect(find.text('Approve & Post'), findsOneWidget);
      expect(find.text('Reject'), findsOneWidget);
    });

    testWidgets('AiSettingsScreen renders masked API key and provider form',
        (tester) async {
      tester.view.physicalSize = const Size(1280, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      final sampleSettings = CompanyAiSettingsDto(
        primaryProvider: AiProviderType.openAiCompatible,
        allowExternalProvider: true,
        hasApiKey: true,
        apiKeyMask: 'key-••••1234',
        modelName: 'grok-3-mini',
        customEndpointUrl: 'https://api.x.ai/v1/chat/completions',
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            aiSettingsProvider.overrideWith((ref) async => sampleSettings),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: AiSettingsScreen()),
          ),
        ),
      );

      await tester.pumpAndSettle();

      expect(find.text('AI Settings (BYOK)'), findsOneWidget);
      expect(find.text('Configured API Key: key-••••1234'), findsOneWidget);
      expect(find.text('Save Settings'), findsOneWidget);
      expect(find.text('Clear stored API key'), findsOneWidget);
    });
  });
}
