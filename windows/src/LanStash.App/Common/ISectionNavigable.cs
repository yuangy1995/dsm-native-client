using LanStash.Application.Session;

namespace LanStash.App.Common;

/// <summary>
/// 供主窗口视图缓存复用的子分区导航契约：切回已缓存的工作区视图或点击侧栏子入口时通知其平滑切换子页，不销毁页面状态。
/// </summary>
public interface ISectionNavigable
{
    void NavigateToSection(WorkspaceSection section);
}
