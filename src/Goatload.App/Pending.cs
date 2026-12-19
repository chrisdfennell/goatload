using System.Windows;
using Goatload.Core;
using Goatload.Core.Downloads;
using Goatload.Core.Ipc;

namespace Goatload.App;

// Stand-ins until Tasks 13 and 14 build the real dialogs.
public sealed class CatchWindow(CatchRequest req, DownloadManager mgr, Settings s) : Window { }
public sealed class AddUrlWindow(App app) : Window { }
public sealed class SettingsWindow(App app) : Window { }
