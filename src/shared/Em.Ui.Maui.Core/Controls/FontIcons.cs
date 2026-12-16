namespace Em.Ui.Maui.Controls
{
   /// <summary>
   /// A collection of Font Awesome icons in the form of glyph characters, ready to be attached to
   /// <see cref="FontIcon.Glyph"/>.
   /// </summary>
   /// <remarks>
   /// This client uses Font Awesome 7 Free, whose file is carried by this library and registered by it when
   /// the application is built. The values here are written as Unicode codepoints, not as the enum names of
   /// a package: the Font Awesome package used by the WPF client has no Android target, and even its
   /// framework-neutral part does not carry the codepoints. The codepoints of old icons are stable across
   /// major versions, so this table still matches Font Awesome 6 in the WPF client.
   /// </remarks>
   public static class FontIcons
   {
      /// <summary>The name of the font alias that holds all the glyphs in this class.</summary>
      public const string FontFamily = "FontAwesomeSolid";

      /// <summary>The default side length of an icon in device units.</summary>
      public const double DefaultSize = 24d;

      /// <summary>A left arrow, going back to the previous screen.</summary>
      public const string ArrowLeft = "";

      /// <summary>A right arrow, going forward to the next screen.</summary>
      public const string ArrowRight = "";

      /// <summary>A clockwise circular arrow, reloading the content of the screen.</summary>
      public const string RotateRight = "";

      /// <summary>A house, the home screen.</summary>
      public const string House = "";

      /// <summary>A magnifying glass, the mark of a search box.</summary>
      public const string MagnifyingGlass = "";

      /// <summary>A down arrow, the mark of a group that is open.</summary>
      public const string ChevronDown = "";

      /// <summary>A right arrow, the mark of a group that is closed.</summary>
      public const string ChevronRight = "";

      /// <summary>A gear, the mark of settings.</summary>
      public const string Gear = "";

      /// <summary>A plug, the mark of a connection to a server.</summary>
      public const string Plug = "";

      /// <summary>An arrow into a door, starting a session.</summary>
      public const string RightToBracket = "";

      /// <summary>An arrow out of a door, ending a session.</summary>
      public const string RightFromBracket = "";

      /// <summary>A key, the mark of a password.</summary>
      public const string Key = "\uf084";

      /// <summary>A check mark, the mark of a requirement that is met.</summary>
      public const string Check = "\uf00c";

      /// <summary>An envelope, the mark of an e-mail address.</summary>
      public const string Envelope = "";

      /// <summary>A cross, closing a panel.</summary>
      public const string Xmark = "";

      /// <summary>Two stacked bars, the mark of a server.</summary>
      public const string Server = "";

      /// <summary>A half-filled circle, the theme switch button.</summary>
      /// <remarks>
      /// One glyph for both directions, just like the desktop client: the button means "change theme", not "the
      /// theme currently active", so its picture need not change. What names the target theme is the text
      /// beside it, in a place that does have text.
      /// </remarks>
      public const string CircleHalfStroke = "\uf042";

      /// <summary>A crescent moon, the mark of the dark theme.</summary>
      public const string Moon = "";

      /// <summary>A sun, the mark of the light theme.</summary>
      public const string Sun = "";

      /// <summary>A person silhouette, the mark of a user.</summary>
      public const string User = "";

      /// <summary>An open padlock, the mark of a user who has not signed in.</summary>
      public const string LockOpen = "";

      /// <summary>Four large squares, the mark of a collection of modules.</summary>
      public const string TableCellsLarge = "";

      /// <summary>A window, the mark of a module screen.</summary>
      public const string WindowMaximize = "";

      /// <summary>A pen tip, the mark of a signature.</summary>
      public const string PenNib = "";

      /// <summary>A check inside a circle, a signed step.</summary>
      public const string CircleCheck = "";

      /// <summary>A cross inside a circle, a rejected step.</summary>
      public const string CircleXmark = "";

      /// <summary>A clock, a step still waiting.</summary>
      public const string Clock = "";

      /// <summary>A speech bubble, a comment.</summary>
      public const string Comment = "";

      /// <summary>A PDF file, a document preview.</summary>
      public const string FilePdf = "";

      /// <summary>A tray, the mark of an inbox of requests.</summary>
      public const string Inbox = "";

      /// <summary>An arrow leaving a square: opens content in another app.</summary>
      public const string ArrowUpRightFromSquare = "";
      /// <summary>A paper clip, the mark of attachments.</summary>
      public const string Paperclip = "";
      /// <summary>A file of any other type.</summary>
      public const string File = "";
      /// <summary>An image file.</summary>
      public const string FileImage = "";
      /// <summary>A word-processing document.</summary>
      public const string FileWord = "";
      /// <summary>A spreadsheet.</summary>
      public const string FileExcel = "";
      /// <summary>A compressed archive.</summary>
      public const string FileZipper = "";
      /// <summary>A document with text lines.</summary>
      public const string FileLines = "\uf15c";
      /// <summary>A calendar date.</summary>
      public const string Calendar = "\uf073";
      /// <summary>A location marker.</summary>
      public const string LocationDot = "\uf3c5";
      /// <summary>A telephone contact.</summary>
      public const string Phone = "\uf095";
      /// <summary>A group of people.</summary>
      public const string Users = "\uf0c0";
      /// <summary>A payment or commercial value.</summary>
      public const string MoneyBill = "\uf0d6";
      /// <summary>A vertical menu of secondary actions.</summary>
      public const string EllipsisVertical = "\uf142";
      /// <summary>A send action.</summary>
      public const string PaperPlane = "\uf1d8";
      /// <summary>Supporting information.</summary>
      public const string CircleInfo = "\uf05a";
      /// <summary>A closed padlock for a concealed credential.</summary>
      public const string Lock = "\uf023";
      /// <summary>An eye indicating that a credential is visible.</summary>
      public const string Eye = "\uf06e";
      /// <summary>A crossed eye indicating that a credential is concealed.</summary>
      public const string EyeSlash = "\uf070";
      /// <summary>A bug marking a developer-only action.</summary>
      public const string Bug = "\uf188";
      /// <summary>A notification bell; its presence alone does not imply an unread count.</summary>
      public const string Bell = "\uf0f3";
      /// <summary>A pin marking a preferred destination.</summary>
      public const string Thumbtack = "\uf08d";
      /// <summary>An upward disclosure mark for an expanded group.</summary>
      public const string ChevronUp = "\uf077";
      /// <summary>Two upward marks, closing every group.</summary>
      public const string AnglesUp = "\uf102";
      /// <summary>Two downward marks, opening every group.</summary>
      public const string AnglesDown = "\uf103";
      /// <summary>A plus, adding something new.</summary>
      public const string Plus = "\u002b";
      /// <summary>Layers marking a group of destinations.</summary>
      public const string LayerGroup = "\uf5fd";
      /// <summary>A filter action.</summary>
      public const string Filter = "\uf0b0";
      /// <summary>A clipboard with a completed check.</summary>
      public const string ClipboardCheck = "\uf46c";
      /// <summary>A shield marking permissions and protection.</summary>
      public const string ShieldHalved = "\uf3ed";
      /// <summary>A downward arrow into a tray, marking downloads and installed updates.</summary>
      public const string Download = "\uf019";
      /// <summary>A camera.</summary>
      public const string Camera = "\uf030";
      /// <summary>An open folder, marking access to files.</summary>
      public const string FolderOpen = "\uf07c";
   }
}
