using Avalonia.Media;

namespace LanStash.App.Common;

/// <summary>
/// 统一矢量图标路径（24×24 坐标系，对标 macOS SF Symbols / Semi Icons，避免系统字体缺失导致乱码）。
/// </summary>
public static class MacIcons
{
    public const string Sidebar = "M3 5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5zm6 0v14h10V5H9z";
    public const string Folder = "M3 6a2 2 0 0 1 2-2h4.6a2 2 0 0 1 1.4.6L12.4 6H19a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6z";
    public const string FolderOpen = "M3 6a2 2 0 0 1 2-2h4.6a2 2 0 0 1 1.4.6L12.4 6H19a2 2 0 0 1 2 2v2H5.2a2 2 0 0 0-1.9 1.4L2 16V6zm2.2 6H21l-1.8 6.5A2 2 0 0 1 17.3 20H4.5a1.5 1.5 0 0 1-1.4-2L5.2 12z";
    public const string Star = "M12 2.5l2.9 5.9 6.5.9-4.7 4.6 1.1 6.5L12 17.3l-5.8 3.1 1.1-6.5-4.7-4.6 6.5-.9L12 2.5z";
    public const string Clock = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm1 5h-2v6l5.2 3.1 1-1.7-4.2-2.4V7z";
    public const string Globe = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm6.9 6h-3.1a14 14 0 0 0-1.3-3.6A8 8 0 0 1 18.9 8zM12 4.1c.8 1.1 1.5 2.4 1.9 3.9h-3.8c.4-1.5 1.1-2.8 1.9-3.9zM4.2 14a8.2 8.2 0 0 1 0-4h3.4a16 16 0 0 0 0 4H4.2zm.9 2h3.1a14 14 0 0 0 1.3 3.6A8 8 0 0 1 5.1 16zm3.1-8H5.1a8 8 0 0 1 4.4-3.6A14 14 0 0 0 8.2 8zM12 19.9c-.8-1.1-1.5-2.4-1.9-3.9h3.8c-.4 1.5-1.1 2.8-1.9 3.9zm2.3-5.9H9.7a14 14 0 0 1 0-4h4.6a14 14 0 0 1 0 4zm.2 5.6a14 14 0 0 0 1.3-3.6h3.1a8 8 0 0 1-4.4 3.6zm1.9-5.6a16 16 0 0 0 0-4h3.4a8.2 8.2 0 0 1 0 4h-3.4z";
    public const string Link = "M10.6 13.4a1 1 0 0 1 0-1.4l2.8-2.8a1 1 0 1 1 1.4 1.4L12 13.4a1 1 0 0 1-1.4 0zm-2.8 4.2a4 4 0 0 1 0-5.7l2.1-2.1a1 1 0 1 1 1.4 1.4l-2.1 2.1a2 2 0 1 0 2.8 2.8l2.1-2.1a1 1 0 1 1 1.4 1.4l-2.1 2.1a4 4 0 0 1-5.6 0zm5.6-11.2a4 4 0 0 1 5.7 5.6l-2.1 2.1a1 1 0 1 1-1.4-1.4l2.1-2.1a2 2 0 1 0-2.8-2.8l-2.1 2.1a1 1 0 0 1-1.4-1.4l2.1-2.1z";
    public const string Trash = "M9 3h6l1 2h4v2H4V5h4l1-2zm1 6h2v9h-2V9zm4 0h2v9h-2V9zM6 9h12l-1 11a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2L6 9z";
    public const string Photo = "M4 5a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V5zm4.5 3A1.5 1.5 0 1 0 8.5 11 1.5 1.5 0 0 0 8.5 8zM6 17l4-5 3 3.5 2.5-3L18 17H6z";
    public const string Video = "M4 6a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v2.4l4-2.4v12l-4-2.4V18a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6zm2 0v12h9V6H6z";
    public const string Audio = "M12 3v10.55A4 4 0 1 0 14 17V7h5V3h-7z";
    public const string Pdf = "M6 2h8l5 5v13a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2zm7 1.5V8h4.5L13 3.5zM8 12h3.5a2 2 0 0 1 0 4H10v2H8v-6zm2 2.5h1.5a.5.5 0 0 0 0-1H10v1z";
    public const string Archive = "M4 4a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v4H4V4zm1 6h14v9a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2v-9zm5 2v2h4v-2h-4z";
    public const string Code = "M8.6 16.6L4 12l4.6-4.6L7.2 6l-6 6 6 6 1.4-1.4zm6.8 0L20 12l-4.6-4.6L16.8 6l6 6-6 6-1.4-1.4zM13.6 4l-3.2 16-2-.4L11.6 3.6l2 .4z";
    public const string Chat = "M4 5a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H9l-5 4V5z";
    public const string Download = "M12 3v11.6l3.6-3.6 1.4 1.4-6 6-6-6 1.4-1.4 3.6 3.6V3h2zm-7 16h14v2H5v-2z";
    public const string Upload = "M11 16V4.4L7.4 8 6 6.6l6-6 6 6L16.6 8 13 4.4V16h-2zm-6 3h14v2H5v-2z";
    public const string Container = "M12 2L3 7v10l9 5 9-5V7l-9-5zm0 2.3L18.6 8 12 11.7 5.4 8 12 4.3zM5 9.8l6 3.4v6.5l-6-3.4V9.8zm8 9.9v-6.5l6-3.4v6.5l-6 3.4z";
    public const string VirtualMachine = "M3 5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2h-5v2h3v2H7v-2h3v-2H5a2 2 0 0 1-2-2V5zm2 0v10h14V5H5z";
    public const string Server = "M4 4a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V4zm0 10a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-4zm3-9a1 1 0 1 0 0 2 1 1 0 0 0 0-2zm0 10a1 1 0 1 0 0 2 1 1 0 0 0 0-2z";
    public const string Transfer = "M7 7h11.6l-2.3-2.3 1.4-1.4L22.4 8l-4.7 4.7-1.4-1.4L18.6 9H7V7zm10 10H5.4l2.3 2.3-1.4 1.4L1.6 16l4.7-4.7 1.4 1.4L5.4 15H17v2z";
    public const string Settings = "M12 8.5a3.5 3.5 0 1 0 0 7 3.5 3.5 0 0 0 0-7zm9.4 2.5l-1.9-.6a7.6 7.6 0 0 0-.7-1.7l.9-1.8-2.1-2.1-1.8.9a7.6 7.6 0 0 0-1.7-.7l-.6-1.9h-3l-.6 1.9a7.6 7.6 0 0 0-1.7.7l-1.8-.9-2.1 2.1.9 1.8a7.6 7.6 0 0 0-.7 1.7l-1.9.6v3l1.9.6c.2.6.4 1.2.7 1.7l-.9 1.8 2.1 2.1 1.8-.9c.5.3 1.1.5 1.7.7l.6 1.9h3l.6-1.9c.6-.2 1.2-.4 1.7-.7l1.8.9 2.1-2.1-.9-1.8c.3-.5.5-1.1.7-1.7l1.9-.6v-3z";
    public const string Logout = "M10 3H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h5v-2H5V5h5V3zm6.6 4.6l-1.4 1.4 2.3 2.3H9v2h8.5l-2.3 2.3 1.4 1.4L21.6 12l-5-4.4z";
    public const string ChevronRight = "M9 6l6 6-6 6-1.4-1.4L12.2 12 7.6 7.4 9 6z";
    public const string ChevronDown = "M6 9l6 6 6-6-1.4-1.4L12 12.2 7.4 7.6 6 9z";
    public const string Back = "M15 6l-6 6 6 6 1.4-1.4L11.8 12l4.6-4.6L15 6z";
    public const string Forward = "M9 6l6 6-6 6-1.4-1.4L12.2 12 7.6 7.4 9 6z";
    public const string Up = "M12 5l-6 6 1.4 1.4L11 8.8V19h2V8.8l3.6 3.6L18 11l-6-6z";
    public const string ArrowUp = "M12 5l-6 6 1.4 1.4L11 8.8V19h2V8.8l3.6 3.6L18 11l-6-6z";
    public const string ArrowDown = "M12 19l6-6-1.4-1.4L13 15.2V5h-2v10.2l-3.6-3.6L6 13l6 6z";
    public const string Refresh = "M17.6 6.4A8 8 0 1 0 19.8 14h-2.1a6 6 0 1 1-1.5-6.2L13 11h7V4l-2.4 2.4z";
    public const string Retry = "M17.6 6.4A8 8 0 1 0 19.8 14h-2.1a6 6 0 1 1-1.5-6.2L13 11h7V4l-2.4 2.4z";
    public const string Grid = "M3 3h8v8H3V3zm10 0h8v8h-8V3zM3 13h8v8H3v-8zm10 0h8v8h-8v-8z";
    public const string List = "M4 6h16v2H4V6zm0 5h16v2H4v-2zm0 5h16v2H4v-2z";
    public const string NewFolder = "M3 6a2 2 0 0 1 2-2h4.6a2 2 0 0 1 1.4.6L12.4 6H19a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6zm9 4h-2v2H8v2h2v2h2v-2h2v-2h-2v-2z";
    public const string Info = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm1 15h-2v-6h2v6zm0-8h-2V7h2v2z";
    public const string File = "M6 2h8l5 5v13a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2zm7 1.5V8h4.5L13 3.5z";
    public const string FileDoc = File;
    public const string Plus = "M11 5h2v6h6v2h-6v6h-2v-6H5v-2h6V5z";
    public const string Minus = "M5 11h14v2H5v-2z";
    public const string Close = "M18.3 5.7a1 1 0 0 0-1.4 0L12 10.6 7.1 5.7a1 1 0 1 0-1.4 1.4L10.6 12l-4.9 4.9a1 1 0 1 0 1.4 1.4L12 13.4l4.9 4.9a1 1 0 0 0 1.4-1.4L13.4 12l4.9-4.9a1 1 0 0 0 0-1.4z";
    public const string Play = "M8 5v14l11-7L8 5z";
    public const string Pause = "M6 5h4v14H6V5zm8 0h4v14h-4V5z";
    public const string Stop = "M6 6h12v12H6V6z";
    public const string Search = "M10.5 3a7.5 7.5 0 1 0 4.6 13.4l4.2 4.2 1.4-1.4-4.2-4.2A7.5 7.5 0 0 0 10.5 3zm0 2a5.5 5.5 0 1 1 0 11 5.5 5.5 0 0 1 0-11z";
    public const string Copy = "M8 7a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2h-8a2 2 0 0 1-2-2V7zm2 0v11h8V7h-8zM4 4a2 2 0 0 1 2-2h9v2H6v12H4V4z";
    public const string Cut = "M9.6 7.6a3 3 0 1 0-2 2l2.3 2.4-2.3 2.4a3 3 0 1 0 2 2L12 14l6.3 6.3 1.4-1.4L13.4 12l6.3-6.3-1.4-1.4L12 10.6 9.6 7.6zM6.5 7A1.5 1.5 0 1 1 8 8.5 1.5 1.5 0 0 1 6.5 7zm0 10A1.5 1.5 0 1 1 8 15.5 1.5 1.5 0 0 1 6.5 17z";
    public const string Paste = "M9 2h6a2 2 0 0 1 2 2h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2a2 2 0 0 1 2-2zm0 2v2h6V4H9zM5 6v14h14V6h-2v2H7V6H5z";
    public const string Share = "M18 16a3 3 0 0 0-2.2 1l-6.9-4a3.1 3.1 0 0 0 0-2l6.9-4A3 3 0 1 0 15 5a3 3 0 0 0 .1.7l-6.9 4a3 3 0 1 0 0 4.6l6.9 4A3 3 0 1 0 18 16z";
    public const string Shield = "M12 2L4 5v6.1c0 5.1 3.4 9.8 8 10.9 4.6-1.1 8-5.8 8-10.9V5l-8-3zm0 2.2l6 2.3v4.6c0 4-2.6 7.7-6 8.8-3.4-1.1-6-4.8-6-8.8V6.5l6-2.3z";
    public const string Terminal = "M3 5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5zm2 0v14h14V5H5zm2.7 4.3L10.4 12l-2.7 2.7 1.4 1.4 4.1-4.1-4.1-4.1-1.4 1.4zM12 15h5v2h-5v-2z";
    public const string Log = "M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2zm0 2v14h14V5H5zm2 3h10v2H7V8zm0 4h10v2H7v-2zm0 4h7v2H7v-2z";
    public const string Check = "M9.5 16.2L5.3 12l-1.4 1.4 5.6 5.6 10.6-10.6-1.4-1.4-9.2 9.2z";
    public const string Warning = "M12 3L2 20h20L12 3zm1 13h-2v2h2v-2zm0-6h-2v4h2v-4z";
    public const string Error = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm3.5 12.1L14.1 15.5 12 13.4l-2.1 2.1-1.4-1.4 2.1-2.1-2.1-2.1 1.4-1.4 2.1 2.1 2.1-2.1 1.4 1.4-2.1 2.1 2.1 2.1z";
    public const string Pin = "M16 3l5 5-1.4 1.4-1.6-1.6-3.3 3.3 1.3 4.3-1.5 1.5-3.5-3.5-5.6 5.6H4v-1.4l5.6-5.6-3.5-3.5 1.5-1.5 4.3 1.3 3.3-3.3-1.6-1.6L16 3z";
    public const string Send = "M3 20l19-8L3 4v6.5L15 12 3 13.5V20z";
    public const string Paperclip = "M16.5 6.5l-7.8 7.8a2 2 0 1 0 2.8 2.8l8.5-8.5a4 4 0 0 0-5.7-5.7l-9.2 9.2a6 6 0 0 0 8.5 8.5l7.8-7.8-1.4-1.4-7.8 7.8a4 4 0 1 1-5.7-5.7l9.2-9.2a2 2 0 1 1 2.8 2.8l-8.5 8.5a.5.5 0 0 1-.7-.7l7.8-7.8-1.1-1.1z";
    public const string Tray = "M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zm0 2v8h4.5a3.5 3.5 0 0 0 7 0H20V6H4z";
    public const string Edit = "M3 17.2V21h3.8L17.8 10l-3.8-3.8L3 17.2zm17.7-10.2a1 1 0 0 0 0-1.4l-2.3-2.3a1 1 0 0 0-1.4 0l-1.8 1.8 3.8 3.8 1.7-1.9z";
    public const string Eye = "M12 5C6.5 5 2.2 8.4 1 12c1.2 3.6 5.5 7 11 7s9.8-3.4 11-7c-1.2-3.6-5.5-7-11-7zm0 11a4 4 0 1 1 0-8 4 4 0 0 1 0 8zm0-6a2 2 0 1 0 0 4 2 2 0 0 0 0-4z";
    public const string Key = "M7 14a5 5 0 1 1 4.9-6H22v4h-2v2h-3v-2h-5.1A5 5 0 0 1 7 14zm0-7a2 2 0 1 0 0 4 2 2 0 0 0 0-4z";
    public const string HardDrive = "M3 13l2.6-7.4A2 2 0 0 1 7.5 4h9a2 2 0 0 1 1.9 1.6L21 13v5a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-5zm2 1v4h14v-4H5zm10 1a1 1 0 1 1 0 2 1 1 0 0 1 0-2zm-3 0a1 1 0 1 1 0 2 1 1 0 0 1 0-2z";
    public const string ExternalLink = "M14 3h7v7h-2V6.4l-9.3 9.3-1.4-1.4L17.6 5H14V3zM5 5h6v2H7v10h10v-4h2v6H5V5z";
    public const string Filter = "M3 5h18l-7 8v6l-4-2v-4L3 5z";
    public const string Users = "M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zm0 2c-3.3 0-6 1.8-6 4v2h12v-2c0-2.2-2.7-4-6-4zm7-2a3 3 0 1 0 0-6 3 3 0 0 0 0 6zm0 2c-.7 0-1.4.1-2 .3 1.2.9 2 2.2 2 3.7v2h5v-2c0-2.2-2.2-4-5-4z";
    public const string Layers = "M12 2L2 7l10 5 10-5-10-5zm0 12.2L4.2 10.3 2 11.5l10 5 10-5-2.2-1.2L12 14.2zm0 4L4.2 14.3 2 15.5l10 5 10-5-2.2-1.2L12 18.2z";
    public const string Activity = "M3 12h4l2.5-7 4 14 2.5-7h5";
    public const string Sun = "M12 7a5 5 0 1 0 0 10 5 5 0 0 0 0-10zm-1-5h2v3h-2V2zm0 17h2v3h-2v-3zM2 11h3v2H2v-2zm17 0h3v2h-3v-2zM4.2 5.6l1.4-1.4 2.1 2.1-1.4 1.4-2.1-2.1zm12.1 12.1l1.4-1.4 2.1 2.1-1.4 1.4-2.1-2.1zM18.4 4.2l1.4 1.4-2.1 2.1-1.4-1.4 2.1-2.1zM6.3 16.3l1.4 1.4-2.1 2.1-1.4-1.4 2.1-2.1z";
    public const string Moon = "M20.4 14.5A8.5 8.5 0 0 1 9.5 3.6a8.5 8.5 0 1 0 10.9 10.9z";
    public const string Monitor = "M3 4a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2h-5v2h3v2H7v-2h3v-2H5a2 2 0 0 1-2-2V4zm2 0v11h14V4H5z";
    public const string VolumeOn = "M3 9v6h4l5 5V4L7 9H3zm13.5 3a4.5 4.5 0 0 0-2.5-4.03v8.05A4.49 4.49 0 0 0 16.5 12zM14 3.23v2.06A7 7 0 0 1 19 12a7 7 0 0 1-5 6.71v2.06A9 9 0 0 0 21 12a9 9 0 0 0-7-8.77z";
    public const string VolumeMute = "M16.5 12a4.5 4.5 0 0 0-2.5-4.03v2.21l2.45 2.45c.03-.2.05-.41.05-.63zm2.5 0c0 .94-.2 1.82-.54 2.64l1.51 1.51A8.8 8.8 0 0 0 21 12a9 9 0 0 0-7-8.77v2.06A7 7 0 0 1 19 12zM4.27 3L3 4.27 7.73 9H3v6h4l5 5v-6.73l4.25 4.25a6.97 6.97 0 0 1-2.25 1.18v2.06a8.9 8.9 0 0 0 3.69-1.81L19.73 21 21 19.73l-9-9L4.27 3zM12 4L9.91 6.09 12 8.18V4z";
    public const string Repeat = "M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4z";
    public const string SkipBack = "M12 5V1L7 6l5 5V7a6 6 0 1 1-6 6H4a8 8 0 1 0 8-8z";
    public const string SkipForward = "M12 5V1l5 5-5 5V7a6 6 0 1 0 6 6h2a8 8 0 1 1-8-8z";
    public const string Fullscreen = "M7 14H5v5h5v-2H7v-3zm-2-4h2V7h3V5H5v5zm12 7h-3v2h5v-5h-2v3zM14 5v2h3v3h2V5h-5z";
    public const string FullscreenExit = "M5 16h3v3h2v-5H5v2zm3-8H5v2h5V5H8v3zm6 11h2v-3h3v-2h-5v5zm2-11V5h-2v5h5V8h-3z";
    public const string Keyboard = "M20 5H4a2 2 0 0 0-2 2v10a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2zm-9 3h2v2h-2V8zm0 3h2v2h-2v-2zM8 8h2v2H8V8zm0 3h2v2H8v-2zm-1 2H5v-2h2v2zm0-3H5V8h2v2zm9 7H8v-2h8v2zm0-4h-2v-2h2v2zm0-3h-2V8h2v2zm3 3h-2v-2h2v2zm0-3h-2V8h2v2z";
    public const string Mic = "M12 14a3 3 0 0 0 3-3V6a3 3 0 0 0-6 0v5a3 3 0 0 0 3 3zm5-3a1 1 0 1 0-2 0 3 3 0 0 1-6 0 1 1 0 1 0-2 0 5 5 0 0 0 4 4.9V19H8v2h8v-2h-3v-3.1A5 5 0 0 0 17 11z";
    public const string MoreHorizontal = "M6 10a2 2 0 1 0 0 4 2 2 0 0 0 0-4zm6 0a2 2 0 1 0 0 4 2 2 0 0 0 0-4zm6 0a2 2 0 1 0 0 4 2 2 0 0 0 0-4z";
    public const string Reply = "M10 9V5l-7 7 7 7v-4.1c5 0 8.5 1.6 11 5.1-1-5-4-10-11-11z";
    public const string Poll = "M4 6h10v3H4V6zm0 5h16v3H4v-3zm0 5h7v3H4v-3z";
    public const string Sparkles = "M12 2l1.8 5.2L19 9l-5.2 1.8L12 16l-1.8-5.2L5 9l5.2-1.8L12 2zm7 12l.9 2.6L22.5 17.5l-2.6.9L19 21l-.9-2.6-2.6-.9 2.6-.9L19 14z";

    public static StreamGeometry Parse(string data) => StreamGeometry.Parse(data);
}
