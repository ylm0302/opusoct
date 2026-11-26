using Avalonia.Controls;
using Octopus.App.Localization;

namespace Octopus.App.Dialogs;

/// <summary>
/// The body of the "delete this session" dialog: the row's agent mark and title, then what deleting costs. The
/// dialog's own title and buttons stay Arc's, so it matches every other dialog in the app.
/// </summary>
public partial class SessionDeleteView : UserControl
{
    public SessionDeleteView() : this("", "", "", "")
    {
    }

    public SessionDeleteView(string agentId, string agentName, string sessionTitle, string whenText)
    {
        InitializeComponent();
        AgentMark.AgentId = agentId;
        AgentMark.AgentName = agentName;
        TitleText.Text = sessionTitle;
        MetaText.Text = string.IsNullOrWhiteSpace(whenText) ? agentName : $"{agentName} · {whenText}";
        WarningText.Text = AppLangResources.Format(AppLangResourceKind.PanelDeleteSessionConfirmBody, agentName);
    }
}
