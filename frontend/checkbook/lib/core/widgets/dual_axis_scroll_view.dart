import 'package:material_ui/material_ui.dart';

/// Wraps a wide/tall child (such as a [DataTable]) with visible vertical and
/// horizontal [Scrollbar]s using dedicated, properly disposed controllers.
class DualAxisScrollView extends StatefulWidget {
  const DualAxisScrollView({
    super.key,
    required this.child,
    this.maxHeight,
    this.thumbVisibility = true,
    this.enableHorizontal = true,
  });

  final Widget child;
  final double? maxHeight;
  final bool thumbVisibility;
  final bool enableHorizontal;

  @override
  State<DualAxisScrollView> createState() => _DualAxisScrollViewState();
}

class _DualAxisScrollViewState extends State<DualAxisScrollView> {
  final ScrollController _verticalController = ScrollController();
  final ScrollController _horizontalController = ScrollController();

  @override
  void dispose() {
    _verticalController.dispose();
    _horizontalController.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final Widget content = widget.enableHorizontal
        ? LayoutBuilder(
            builder: (context, constraints) {
              return Scrollbar(
                controller: _verticalController,
                thumbVisibility: widget.thumbVisibility,
                child: SingleChildScrollView(
                  controller: _verticalController,
                  scrollDirection: Axis.vertical,
                  child: Scrollbar(
                    controller: _horizontalController,
                    thumbVisibility: widget.thumbVisibility,
                    notificationPredicate: (notification) =>
                        notification.depth == 0,
                    child: SingleChildScrollView(
                      controller: _horizontalController,
                      scrollDirection: Axis.horizontal,
                      child: ConstrainedBox(
                        constraints: BoxConstraints(
                          minWidth: constraints.maxWidth.isFinite
                              ? constraints.maxWidth
                              : 0,
                        ),
                        child: widget.child,
                      ),
                    ),
                  ),
                ),
              );
            },
          )
        : Scrollbar(
            controller: _verticalController,
            thumbVisibility: widget.thumbVisibility,
            child: SingleChildScrollView(
              controller: _verticalController,
              scrollDirection: Axis.vertical,
              child: widget.child,
            ),
          );

    if (widget.maxHeight != null) {
      return ConstrainedBox(
        constraints: BoxConstraints(maxHeight: widget.maxHeight!),
        child: content,
      );
    }
    return content;
  }
}
