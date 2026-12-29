import 'package:material_ui/material_ui.dart';
import '../../sales/domain/invoice_models.dart';
import '../../sales/presentation/sales_screen.dart';

class PurchasesScreen extends StatelessWidget {
  const PurchasesScreen({
    super.key,
    this.isActiveTab = true,
    this.onOpenForm,
  });

  final bool isActiveTab;
  final void Function({
    bool isReturn,
    InvoiceDto? existingInvoice,
    List<InvoiceDto>? allInvoices,
    int initialIndex,
  })? onOpenForm;

  @override
  Widget build(BuildContext context) {
    return InvoiceScreen(
      isPurchase: true,
      isActiveTab: isActiveTab,
      onOpenForm: onOpenForm,
    );
  }
}
