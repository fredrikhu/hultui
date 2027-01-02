using HultUI;
using PenSample;

// A page to draw on with a pen, a finger or the mouse (docs/PEN.md). The line is as wide as the pen
// presses, the eraser end rubs strokes out, a ring shows where the tip will land, and the palm of the
// hand that holds the pen draws nothing. The barrel's button opens the menu.

using var app = new Application("HultUI - Pen", 960, 680);
app.SetRoot(new DrawingPage().Mount());
app.Run();
