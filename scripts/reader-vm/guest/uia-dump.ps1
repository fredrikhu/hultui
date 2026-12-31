<#
.SYNOPSIS
Prints the UI Automation properties of the focused element and its control-view ancestors, as an
Inspect-style text dump. Runs in the guest's desktop session (an agent job). docs/plans/24-reader-vm.md 7.2.

.DESCRIPTION
Two clients:
- "core": UIA's own COM client (CUIAutomation, UIAutomationCore.dll), which Narrator uses: its Win32 proxies
  (an EDIT, a menu bar) are the ones Narrator hears. Properties by id (GetCurrentPropertyValueEx, ignoring
  defaults), so no interop library is needed; a property the element does not support prints
  "(not supported)", not its default.
- "managed": .NET Framework's System.Windows.Automation, for the focused element's pattern list by name. It
  has proxies of its own for Win32 controls, so where the two differ, the core one is what Narrator gets.

-Tree prints instead every element in the control view of the focused element's window (core client): its
control type, name and heading level, what a form says of it (its label, required, valid, its help text and what
describes it) where it says any, what a table, a row or a cell says (its patterns, counts, place and headers), and for
one with the Text pattern the style (StyleId) of each paragraph, and of each run of one format its font and its
annotations (a misspelled word's).
#>
param([int]$MaxLevels = 8, [switch]$Tree)
$ErrorActionPreference = 'Stop'

if (-not ('ReaderUia.Dump' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
namespace ReaderUia {
    // Only the slots before the methods used are declared, in vtable order; a placeholder is never called.
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IUIAutomation {
        void CompareElements(); void CompareRuntimeIds(); void GetRootElement(); void ElementFromHandle(); void ElementFromPoint();
        IUIAutomationElement GetFocusedElement();
        void GetRootElementBuildCache(); void ElementFromHandleBuildCache(); void ElementFromPointBuildCache(); void GetFocusedElementBuildCache();
        void CreateTreeWalker();
        IUIAutomationTreeWalker GetControlViewWalker();
    }
    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IUIAutomationElement {
        void SetFocus(); void GetRuntimeId(); void FindFirst(); void FindAll(); void FindFirstBuildCache(); void FindAllBuildCache(); void BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)] object GetCurrentPropertyValue(int propertyId);
        // ignoreDefaultValue: a property the element does not support gives UIA's "not supported" object,
        // not the property's default (GetCurrentPropertyValue gives "" for a Value.Value no one provides).
        [return: MarshalAs(UnmanagedType.Struct)] object GetCurrentPropertyValueEx(int propertyId, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaultValue);
        void GetCachedPropertyValue(); void GetCachedPropertyValueEx(); void GetCurrentPatternAs(); void GetCachedPatternAs();
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetCurrentPattern(int patternId);
    }
    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IUIAutomationElementArray { int GetLength(); IUIAutomationElement GetElement(int index); }
    [ComImport, Guid("4042c624-389c-4afc-a630-9df854a541fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IUIAutomationTreeWalker {
        IUIAutomationElement GetParentElement(IUIAutomationElement element);
        IUIAutomationElement GetFirstChildElement(IUIAutomationElement element);
        void GetLastChildElement();
        IUIAutomationElement GetNextSiblingElement(IUIAutomationElement element);
    }
    [ComImport, Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IUIAutomationTextPattern {
        void RangeFromPoint(); void RangeFromChild(); void GetSelection(); void GetVisibleRanges();
        IUIAutomationTextRange DocumentRange();
    }
    [ComImport, Guid("a543cc6a-f4ae-494b-8239-c814481187a8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IUIAutomationTextRange {
        IUIAutomationTextRange Clone(); void Compare(); void CompareEndpoints();
        void ExpandToEnclosingUnit(int unit);
        void FindAttribute(); void FindText();
        [return: MarshalAs(UnmanagedType.Struct)] object GetAttributeValue(int attribute);
        void GetBoundingRectangles(); void GetEnclosingElement();
        [return: MarshalAs(UnmanagedType.BStr)] string GetText(int maxLength);
        int Move(int unit, int count);
        void MoveEndpointByUnit(); 
        void MoveEndpointByRange(int endpoint, IUIAutomationTextRange target, int targetEndpoint);
    }
    public static class Dump {
        static readonly int[] Ids = { 30005, 30003, 30004, 30011, 30012, 30024, 30107, 30019, 30008, 30009, 30010, 30016, 30017,
            30013, 30159, 30026, 30007, 30006, 30152, 30153, 30154, 30045, 30046, 30070, 30079, 30092, 30095, 30096, 30093 };
        static readonly string[] Names = { "Name", "ControlType", "LocalizedControlType", "AutomationId", "ClassName", "FrameworkId",
            "ProviderDescription", "IsPassword", "HasKeyboardFocus", "IsKeyboardFocusable", "IsEnabled", "IsControlElement",
            "IsContentElement", "HelpText", "FullDescription", "ItemStatus", "AccessKey", "AcceleratorKey", "PositionInSet",
            "SizeOfSet", "Level", "Value.Value", "Value.IsReadOnly", "ExpandCollapse.State", "SelectionItem.IsSelected",
            "LegacyIAccessible.Name", "LegacyIAccessible.Role", "LegacyIAccessible.State", "LegacyIAccessible.Value" };
        static readonly int[] PatternIds = { 30031, 30028, 30043, 30040, 30036, 30037, 30041, 30034, 30035, 30044, 30090 };
        static readonly string[] PatternNames = { "Invoke", "ExpandCollapse", "Value", "Text", "SelectionItem", "Selection",
            "Toggle", "Scroll", "ScrollItem", "Window", "LegacyIAccessible" };
        static readonly Dictionary<int, string> Types = new Dictionary<int, string> {
            {50000,"Button"},{50002,"CheckBox"},{50003,"ComboBox"},{50004,"Edit"},{50007,"ListItem"},{50008,"List"},{50009,"Menu"},
            {50010,"MenuBar"},{50011,"MenuItem"},{50018,"Tab"},{50019,"TabItem"},{50020,"Text"},{50021,"ToolBar"},{50023,"Tree"},
            {50024,"TreeItem"},{50025,"Custom"},{50026,"Group"},{50028,"DataGrid"},{50029,"DataItem"},{50030,"Document"},{50031,"SplitButton"},{50034,"Header"},{50035,"HeaderItem"},{50036,"Table"},{50032,"Window"},{50033,"Pane"},{50037,"TitleBar"} };

        static string Show(IUIAutomationElement e, int id) {
            object v;
            try { v = e.GetCurrentPropertyValueEx(id, true); }
            catch (Exception x) { return "(error 0x" + x.HResult.ToString("X8") + ")"; }   // E_ACCESSDENIED comes as UnauthorizedAccessException
            if (v == null) return "(empty)";
            if (Marshal.IsComObject(v)) return "(not supported)";   // UIA's reserved "not supported" object
            if (id == 30003 && v is int) { string n; return Types.TryGetValue((int)v, out n) ? n + " (" + v + ")" : v.ToString(); }
            if ((id == 30095 || id == 30096) && v is int) return "0x" + ((int)v).ToString("X");
            if (v is string) return "\"" + v + "\"";
            return v.ToString();
        }

        public static string RunTree() {
            var uia = (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e")));
            var walker = uia.GetControlViewWalker();
            // The outermost element below the desktop: a XAML island's window sits inside the app's.
            IUIAutomationElement window = uia.GetFocusedElement();
            for (var up = walker.GetParentElement(window); up != null; up = walker.GetParentElement(up)) {
                if (walker.GetParentElement(up) == null) break;
                window = up;
            }
            var sb = new StringBuilder();
            Tree(walker, window, 0, sb);
            return sb.ToString();
        }

        static void Tree(IUIAutomationTreeWalker walker, IUIAutomationElement e, int depth, StringBuilder sb) {
            sb.Append(' ', depth * 2).Append(Show(e, 30003)).Append(' ').Append(Show(e, 30005))
                .Append(" HeadingLevel ").Append(Show(e, 30173)).Append(" Level ").Append(Show(e, 30154))
                .Append(" LocalizedControlType ").AppendLine(Show(e, 30004));
            Form(e, depth + 1, sb);
            Table(e, depth + 1, sb);
            object text = null;
            try { text = e.GetCurrentPattern(10014); } catch { }
            if (text is IUIAutomationTextPattern) { Styles((IUIAutomationTextPattern)text, depth + 1, sb); Runs((IUIAutomationTextPattern)text, depth + 1, sb); }
            for (var c = walker.GetFirstChildElement(e); c != null; c = walker.GetNextSiblingElement(c)) Tree(walker, c, depth + 1, sb);
        }

        static void Form(IUIAutomationElement e, int depth, StringBuilder sb) {
            int[] ids = { 30018, 30025, 30103, 30013, 30159, 30105 };
            string[] names = { "LabeledBy", "IsRequiredForForm", "IsDataValidForForm", "HelpText", "FullDescription", "DescribedBy" };
            var said = new List<string>();
            for (int i = 0; i < ids.Length; i++) {
                object v;
                try { v = e.GetCurrentPropertyValueEx(ids[i], true); } catch (Exception x) { v = "(error 0x" + x.HResult.ToString("X8") + ")"; }
                if (v == null || v is string && (string)v == "") continue;
                if (v is IUIAutomationElement) v = "[" + Show((IUIAutomationElement)v, 30005) + "]";
                else if (v is IUIAutomationElementArray) {
                    var all = (IUIAutomationElementArray)v;
                    var each = new List<string>();
                    for (int k = 0; k < all.GetLength(); k++) each.Add(Show(all.GetElement(k), 30005));
                    v = "[" + string.Join(", ", each) + "]";
                }
                else if (Marshal.IsComObject(v)) continue;   // not supported
                said.Add(names[i] + " " + v);
            }
            if (said.Count > 0) sb.Append(' ', depth * 2).AppendLine(string.Join(" | ", said));
        }

        // What a table, a row or a cell says of itself: nothing for an element with none of a table's patterns.
        static void Table(IUIAutomationElement e, int depth, StringBuilder sb) {
            int[] has = { 30030, 30038, 30029, 30039 };
            int type = 0;
            try { object c = e.GetCurrentPropertyValue(30003); if (c is int) type = (int)c; } catch { }
            bool any = type == 50028 || type == 50029 || type == 50034 || type == 50035;   // DataGrid, DataItem, Header, HeaderItem
            foreach (int id in has) { object v = null; try { v = e.GetCurrentPropertyValue(id); } catch { } any |= v is bool && (bool)v; }
            if (!any) return;
            int[] ids = { 30012, 30024, 30062, 30063, 30083, 30082, 30081, 30064, 30065, 30066, 30067, 30068, 30085, 30084, 30045, 30079, 30026, 30013, 30009, 30022, 30152, 30153 };
            string[] names = { "ClassName", "FrameworkId", "RowCount", "ColumnCount", "RowOrColumnMajor", "ColumnHeaders", "RowHeaders", "Row", "Column",
                "RowSpan", "ColumnSpan", "ContainingGrid", "ColumnHeaderItems", "RowHeaderItems", "Value", "IsSelected", "ItemStatus", "HelpText", "IsKeyboardFocusable", "IsOffscreen",
                "PositionInSet", "SizeOfSet" };
            var said = new List<string>();
            for (int i = 0; i < ids.Length; i++) {
                object v;
                try { v = e.GetCurrentPropertyValueEx(ids[i], true); } catch (Exception x) { v = "(error 0x" + x.HResult.ToString("X8") + ")"; }
                if (v == null) continue;
                if (v is IUIAutomationElement) v = "[" + Show((IUIAutomationElement)v, 30005) + "]";
                else if (v is IUIAutomationElementArray) {
                    var all = (IUIAutomationElementArray)v;
                    var each = new List<string>();
                    for (int k = 0; k < all.GetLength(); k++) each.Add(Show(all.GetElement(k), 30005));
                    v = "[" + string.Join(", ", each) + "]";
                }
                else if (Marshal.IsComObject(v)) continue;   // not supported
                said.Add(names[i] + " " + v);
            }
            var pats = new List<string>();
            int[] patIds = { 30030, 30038, 30029, 30039, 30036, 30037, 30035, 30031, 30043, 30109, 30108 };
            string[] patNames = { "Grid", "Table", "GridItem", "TableItem", "SelectionItem", "Selection", "ScrollItem", "Invoke", "Value", "VirtualizedItem", "ItemContainer" };
            for (int i = 0; i < patIds.Length; i++) { object v = null; try { v = e.GetCurrentPropertyValue(patIds[i]); } catch { } if (v is bool && (bool)v) pats.Add(patNames[i]); }
            sb.Append(' ', depth * 2).Append(string.Join(" | ", said)).Append(" | Patterns ").AppendLine(string.Join(", ", pats));
        }

        static void Styles(IUIAutomationTextPattern pattern, int depth, StringBuilder sb) {
            var r = pattern.DocumentRange();
            r.MoveEndpointByRange(1, r, 0);
            for (int i = 0; i < 20; i++) {
                r.ExpandToEnclosingUnit(4);
                object id = r.GetAttributeValue(40034), name = r.GetAttributeValue(40033);
                sb.Append(' ', depth * 2).Append("paragraph \"").Append(r.GetText(60).TrimEnd('\r', '\n')).Append("\" StyleId ")
                    .Append(id == null ? "(empty)" : Marshal.IsComObject(id) ? "(not supported or mixed)" : id.ToString())
                    .Append(" StyleName ").AppendLine(name == null ? "(empty)" : Marshal.IsComObject(name) ? "(not supported or mixed)" : name.ToString());
                if (r.Move(4, 1) == 0) break;
            }
        }

        // The font of each run, as the Format unit cuts the text: a client that tells formatting goes by it.
        static void Runs(IUIAutomationTextPattern pattern, int depth, StringBuilder sb) {
            int[] ids = { 40005, 40006, 40007, 40014, 40030, 40026, 40008, 40001 };
            string[] names = { "FontName", "FontSize", "FontWeight", "IsItalic", "UnderlineStyle", "StrikethroughStyle", "ForegroundColor", "BackgroundColor" };
            var r = pattern.DocumentRange();
            r.MoveEndpointByRange(1, r, 0);
            for (int i = 0; i < 60; i++) {
                r.ExpandToEnclosingUnit(1);
                sb.Append(' ', depth * 2).Append("run \"").Append(r.GetText(60).Replace("\r", "\\r").Replace("\n", "\\n")).Append("\"");
                for (int k = 0; k < ids.Length; k++) {
                    object v = r.GetAttributeValue(ids[k]);
                    if (v == null || Marshal.IsComObject(v)) continue;   // not supported, or mixed
                    sb.Append(' ').Append(names[k]).Append(' ').Append(k >= 6 && v is int ? "0x" + ((int)v).ToString("X6") : v.ToString());
                }
                // AnnotationTypes: 60001 is a spelling error. An empty list is a word that was looked at and is right.
                object note = r.GetAttributeValue(40031);
                var notes = note as int[];
                if (notes != null) sb.Append(" AnnotationTypes [").Append(string.Join(", ", notes)).Append(']');
                else if (note is int) sb.Append(" AnnotationTypes ").Append((int)note);
                sb.AppendLine();
                if (r.Move(1, 1) == 0) break;
            }
        }

        public static string Run(int maxLevels) {
            var t = Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"));
            var uia = (IUIAutomation)Activator.CreateInstance(t);
            var walker = uia.GetControlViewWalker();
            var sb = new StringBuilder();
            var e = uia.GetFocusedElement();
            for (int level = 0; e != null && level < maxLevels; level++) {
                sb.AppendLine(level == 0 ? "[core] focused element" : "[core] ancestor " + level);
                for (int i = 0; i < Ids.Length; i++) {
                    sb.AppendLine("  " + Names[i] + ": " + Show(e, Ids[i]));
                }
                var pats = new List<string>();
                for (int i = 0; i < PatternIds.Length; i++) { object v = null; try { v = e.GetCurrentPropertyValue(PatternIds[i]); } catch { } if (v is bool && (bool)v) pats.Add(PatternNames[i]); }
                sb.AppendLine("  Patterns: " + string.Join(", ", pats));
                int ct = 0; try { object c = e.GetCurrentPropertyValue(30003); if (c is int) ct = (int)c; } catch { }
                if (ct == 50032 && level > 0) break;                        // the top-level window ends the chain
                e = walker.GetParentElement(e);
            }
            return sb.ToString();
        }
    }
}
'@
}
if ($Tree) { [ReaderUia.Dump]::RunTree(); return }
[ReaderUia.Dump]::Run($MaxLevels)

# The managed client's pattern list for the focused element, by name.
try {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $f = [System.Windows.Automation.AutomationElement]::FocusedElement
    $pats = ($f.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName -replace 'PatternIdentifiers\.Pattern$', '' }) -join ', '
    "[managed] focused element: `"$($f.Current.Name)`", $($f.Current.ControlType.ProgrammaticName -replace '^ControlType\.', ''), IsPassword $($f.Current.IsPassword)"
    "  Patterns: $pats"
}
catch { "[managed] failed: $($_.Exception.Message)" }
