import 'package:material_ui/material_ui.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:checkbook/features/company/data/financial_year_repository.dart';
import 'package:checkbook/features/company/presentation/company_master_screen.dart';

void main() {
  testWidgets('Company Master renders completely', (WidgetTester tester) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          financialYearsProvider.overrideWith((ref) async => const []),
        ],
        child: const MaterialApp(
          home: Scaffold(body: CompanyMasterScreen()),
        ),
      ),
    );

    // Initial loading might trigger, but eventually it renders the title
    expect(find.text('Company Master'), findsOneWidget);
    
    // Check key fields exist
    expect(find.text('Company Name *'), findsOneWidget);
    expect(find.text('Company Code *'), findsOneWidget);
    expect(find.text('PAN'), findsOneWidget);
  });

  testWidgets('Company Master required validation triggers', (WidgetTester tester) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          financialYearsProvider.overrideWith((ref) async => const []),
        ],
        child: const MaterialApp(
          home: Scaffold(body: CompanyMasterScreen()),
        ),
      ),
    );

    // Wait for frame
    await tester.pumpAndSettle();

    // Tap save without filling required fields
    final saveButton = find.text('Save');
    expect(saveButton, findsOneWidget);
    await tester.tap(saveButton);
    await tester.pumpAndSettle();

    // Verify validation message
    expect(find.text('This field is required'), findsWidgets);
  });
}
