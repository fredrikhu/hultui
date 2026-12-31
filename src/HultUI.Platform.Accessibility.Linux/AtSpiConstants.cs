using System.Runtime.Versioning;
using HultUI.Core.Accessibility;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// AT-SPI2 interface names, well-known paths, numeric enum mappings, and the
/// state bitfield helpers.
/// </summary>
/// <remarks>
/// The numeric role codes are the ABI-stable values from
/// <c>atspi-constants.h</c> (<c>AtspiRole</c>) — verified against a live GTK
/// application on the a11y bus. An assistive technology reads a role number and
/// maps it back to a name, so these must match the toolkit-wide values exactly.
/// </remarks>
[SupportedOSPlatform("linux")]
internal static class AtSpiConstants
{
    // ── Session-bus discovery of the a11y bus address.
    public const string A11yBusService = "org.a11y.Bus";
    public const string A11yBusPath = "/org/a11y/bus";
    public const string A11yBusInterface = "org.a11y.Bus";
    public const string StatusInterface = "org.a11y.Status";

    // ── Registry on the a11y bus. Applications Embed their root here.
    public const string RegistryService = "org.a11y.atspi.Registry";
    public const string RegistryRootPath = "/org/a11y/atspi/accessible/root";
    public const string SocketInterface = "org.a11y.atspi.Socket";

    // ── Per-object interfaces we export.
    public const string AccessibleInterface = "org.a11y.atspi.Accessible";
    public const string ComponentInterface = "org.a11y.atspi.Component";
    public const string ApplicationInterface = "org.a11y.atspi.Application";
    public const string ActionInterface = "org.a11y.atspi.Action";
    public const string ValueInterface = "org.a11y.atspi.Value";
    public const string TextInterface = "org.a11y.atspi.Text";
    public const string CacheInterface = "org.a11y.atspi.Cache";

    // ── Text granularity (AtspiTextGranularity), for GetStringAtOffset.
    public const uint GranularityChar = 0;
    public const uint GranularityWord = 1;
    public const uint GranularitySentence = 2;
    public const uint GranularityLine = 3;
    public const uint GranularityParagraph = 4;

    // ── Text boundaries (AtspiTextBoundaryType), for the older Get*Offset calls.
    public const uint BoundaryChar = 0;
    public const uint BoundaryWordStart = 1;
    public const uint BoundaryWordEnd = 2;
    public const uint BoundarySentenceStart = 3;
    public const uint BoundarySentenceEnd = 4;
    public const uint BoundaryLineStart = 5;
    public const uint BoundaryLineEnd = 6;

    // ── Live-region politeness (AtspiLive), an announcement's detail1.
    public const int LivePolite = 1;
    public const int LiveAssertive = 2;

    // ── Standard freedesktop interfaces every object answers.
    public const string TableInterface = "org.a11y.atspi.Table";
    public const string TableCellInterface = "org.a11y.atspi.TableCell";
    public const string PropertiesInterface = "org.freedesktop.DBus.Properties";
    public const string IntrospectableInterface = "org.freedesktop.DBus.Introspectable";
    public const string PeerInterface = "org.freedesktop.DBus.Peer";

    // ── Event interfaces (signals).
    public const string EventObjectInterface = "org.a11y.atspi.Event.Object";
    public const string EventWindowInterface = "org.a11y.atspi.Event.Window";

    // ── Object-path scheme. The application and its window have well-known paths; every
    // other node is addressed by its ElementId.
    public const string AccessiblePathPrefix = "/org/a11y/atspi/accessible/";
    public const string RootPath = "/org/a11y/atspi/accessible/root";
    public const string WindowPath = "/org/a11y/atspi/accessible/window";
    public const string AccessibleNamespace = "/org/a11y/atspi/accessible";
    public const string CachePath = "/org/a11y/atspi/cache";
    public const string NullPath = "/org/a11y/atspi/null";

    // ── Coordinate types for Component (AtspiCoordType).
    public const uint CoordTypeScreen = 0;
    public const uint CoordTypeWindow = 1;
    public const uint CoordTypeParent = 2;

    // ── Component layer (AtspiComponentLayer). Widgets live in the widget layer.
    public const uint LayerWidget = 3;

    // ── AtspiRole numeric codes (atspi-constants.h). Only the subset we map.
    public const uint RoleInvalid = 0;
    public const uint RoleAlert = 2;
    public const uint RoleCheckBox = 7;
    public const uint RoleComboBox = 11;
    public const uint RoleDialog = 16;
    public const uint RoleFiller = 20;
    public const uint RoleFrame = 23;
    public const uint RoleImage = 27;
    public const uint RoleLabel = 29;
    public const uint RoleList = 31;
    public const uint RoleListItem = 32;
    public const uint RoleMenu = 33;
    public const uint RoleMenuBar = 34;
    public const uint RoleMenuItem = 35;
    public const uint RoleTable = 55;
    public const uint RoleTableCell = 56;
    public const uint RoleTableColumnHeader = 57;
    public const uint RoleTableRow = 90;
    public const uint RolePageTab = 37;
    public const uint RolePageTabList = 38;
    public const uint RolePanel = 39;
    /// <summary>A text input whose <see cref="AccessibilityNode.IsPassword"/> is set — a node
    /// flag, not an <see cref="AccessibilityRole"/>, so <see cref="MapRole"/> never returns it.</summary>
    public const uint RolePasswordText = 40;
    public const uint RolePushButton = 43;
    public const uint RoleRadioButton = 44;
    public const uint RoleScrollBar = 48;
    public const uint RoleScrollPane = 49;
    public const uint RoleSeparator = 50;
    public const uint RoleSlider = 51;
    // 42, between POPUP_MENU (41) and PUSH_BUTTON (43); it was 46, ROOT_PANE, so a reader
    // called every progress bar a root pane.
    public const uint RoleProgressBar = 42;
    public const uint RoleSpinButton = 52;

    public const uint RoleToggleButton = 62;
    public const uint RoleTree = 65;
    public const uint RoleLink = 88;
    public const uint RoleApplication = 75;
    /// <summary>A text field. Not TEXT (61), which GTK 3 used: Orca says "required" and "invalid" for an entry and not
    /// for a text.</summary>
    public const uint RoleEntry = 79;
    public const uint RoleHeading = 83;
    public const uint RoleDocumentWeb = 95;

    public static uint MapRole(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button => RolePushButton,
        AccessibilityRole.TextInput => RoleEntry,
        AccessibilityRole.Label => RoleLabel,
        AccessibilityRole.Image => RoleImage,
        AccessibilityRole.List => RoleList,
        AccessibilityRole.ListItem => RoleListItem,
        AccessibilityRole.ScrollView => RoleScrollPane,
        AccessibilityRole.Slider => RoleSlider,
        AccessibilityRole.ScrollBar => RoleScrollBar,
        AccessibilityRole.ProgressBar => RoleProgressBar,
        AccessibilityRole.SpinButton => RoleSpinButton,
        AccessibilityRole.Checkbox => RoleCheckBox,
        AccessibilityRole.ComboBox => RoleComboBox,
        AccessibilityRole.RadioButton => RoleRadioButton,
        AccessibilityRole.Switch => RoleToggleButton,
        AccessibilityRole.Tab => RolePageTab,
        // The content shown for a tab, which W3C Core-AAM maps to a scroll pane; the page tab
        // list is the strip of tabs.
        AccessibilityRole.TabPanel => RoleScrollPane,
        AccessibilityRole.TabList => RolePageTabList,
        AccessibilityRole.Dialog => RoleDialog,
        AccessibilityRole.Alert => RoleAlert,
        AccessibilityRole.Heading => RoleHeading,
        AccessibilityRole.Link => RoleLink,
        AccessibilityRole.Separator => RoleSeparator,
        AccessibilityRole.Group => RolePanel,
        AccessibilityRole.Tree => RoleTree,
        AccessibilityRole.TreeItem => RoleListItem,
        AccessibilityRole.Application => RoleApplication,
        AccessibilityRole.Document => RoleDocumentWeb,
        AccessibilityRole.Menu => RoleMenu,
        AccessibilityRole.MenuBar => RoleMenuBar,
        AccessibilityRole.MenuItem => RoleMenuItem,
        AccessibilityRole.ColumnHeader => RoleTableColumnHeader,
        AccessibilityRole.Table => RoleTable,
        AccessibilityRole.Row => RoleTableRow,
        AccessibilityRole.Cell => RoleTableCell,
        _ => RolePanel,
    };

    /// <summary>The lowercase, space-separated role name AT-SPI clients expect.</summary>
    public static string RoleName(uint role) => role switch
    {
        RoleAlert => "alert",
        RoleCheckBox => "check box",
        RoleComboBox => "combo box",
        RoleDialog => "dialog",
        RoleFiller => "filler",
        RoleFrame => "frame",
        RoleImage => "image",
        RoleLabel => "label",
        RoleList => "list",
        RoleListItem => "list item",
        RoleMenu => "menu",
        RoleMenuBar => "menu bar",
        RoleMenuItem => "menu item",
        RoleTableColumnHeader => "table column header",
        RoleTable => "table",
        RoleTableRow => "table row",
        RoleTableCell => "table cell",
        RolePageTab => "page tab",
        RolePageTabList => "page tab list",
        RolePanel => "panel",
        RolePasswordText => "password text",
        RolePushButton => "push button",
        RoleRadioButton => "radio button",
        RoleScrollBar => "scroll bar",
        RoleScrollPane => "scroll pane",
        RoleSeparator => "separator",
        RoleSlider => "slider",
        RoleProgressBar => "progress bar",
        RoleSpinButton => "spin button",
        RoleEntry => "entry",
        RoleToggleButton => "toggle button",
        RoleTree => "tree",
        RoleLink => "link",
        RoleApplication => "application",
        RoleHeading => "heading",
        RoleDocumentWeb => "document web",
        _ => "unknown",
    };

    // ── AtspiStateType bit positions (atspi-constants.h). The state set is a
    // 64-bit field marshalled as two uint32 (word 0 = bits 0-31, word 1 = 32-63).
    public const int StateActive = 1;
    public const int StateChecked = 4;
    public const int StateEditable = 7;
    public const int StateEnabled = 8;
    public const int StateExpandable = 9;
    public const int StateExpanded = 10;
    public const int StateFocusable = 11;
    public const int StateFocused = 12;
    public const int StateSelectable = 22;
    public const int StateSelected = 23;
    public const int StateSensitive = 24;
    public const int StateShowing = 25;
    public const int StateVisible = 30;
    public const int StateRequired = 33;
    public const int StateInvalidEntry = 36;
    public const int StateSelectableText = 38;
    public const int StateCheckable = 41;
    public const int StateReadOnly = 43;

    // ── AtspiRelationType (atspi-constants.h).
    public const uint RelationLabelFor = 1;
    public const uint RelationLabelledBy = 2;

    // ── AT-SPI property-name strings used in PropertyChange signals and read
    // by clients through org.freedesktop.DBus.Properties.
    public const string PropAccessibleName = "accessible-name";
    public const string PropAccessibleDescription = "accessible-description";
    public const string PropAccessibleValue = "accessible-value";
    public const string PropAccessibleRole = "accessible-role";

    // ── Attributes: an object's (Accessible.GetAttributes) and a text's (Text.GetAttributeRun).

    /// <summary>A heading's level, as ATK's and GTK's headings give it: what Orca says "heading level 2" from.</summary>
    public const string AttributeLevel = "level";

    /// <summary>What a control that is no number says it is set to, as browsers give it: what Orca reads
    /// as a combo box's choice.</summary>
    public const string AttributeValueText = "valuetext";

    // How a text looks: GTK's names (gtkaccessibletext.h), which were ATK's, and Orca's for the attributes it says.
    public const string AttributeFamilyName = "family-name";
    /// <summary>In points.</summary>
    public const string AttributeSize = "size";
    /// <summary>400 for regular, 700 for bold.</summary>
    public const string AttributeWeight = "weight";
    /// <summary>"normal" or "italic".</summary>
    public const string AttributeStyle = "style";
    /// <summary>"none" or "single".</summary>
    public const string AttributeUnderline = "underline";
    /// <summary>"false" or "true".</summary>
    public const string AttributeStrikethrough = "strikethrough";
    /// <summary>"red,green,blue", each 0 to 255.</summary>
    public const string AttributeForeground = "fg-color";
    public const string AttributeBackground = "bg-color";
    /// <summary>"left", "center" or "right".</summary>
    public const string AttributeJustification = "justification";

    /// <summary>The name of the style a paragraph has ("Heading 2"), as LibreOffice gives it.</summary>
    public const string AttributeParagraphStyle = "paragraph-style";
    /// <summary>What is wrong with a stretch of text, as browsers tell it: <c>spelling</c>. Orca says "misspelled".</summary>
    public const string AttributeInvalid = "invalid";
    public const string InvalidSpelling = "spelling";

    /// <summary>A text's language as a tag ("sv-SE"), as ATK and browsers give it: what Orca speaks it by.</summary>
    public const string AttributeLanguage = "language";

    public static string MapProperty(string accessibilityProperty) => accessibilityProperty switch
    {
        AccessibilityProperties.Name => PropAccessibleName,
        AccessibilityProperties.Description => PropAccessibleDescription,
        AccessibilityProperties.Value => PropAccessibleValue,
        _ => "",
    };
}
