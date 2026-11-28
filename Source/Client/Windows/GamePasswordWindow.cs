using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;
using Verse;

namespace Multiplayer.Client;

public class GamePasswordWindow : AbstractTextInputWindow
{
    public bool returnToServerBrowser;
    private readonly string username;

    public GamePasswordWindow(string username)
    {
        this.username = username;
        title = "MpGamePassword".Translate();
        doCloseX = false;
        closeOnCancel = false;
        closeOnClickedOutside = false;
        acceptBtnLabel = "MpConnectButton".Translate();
        closeBtnLabel = "CancelButton".Translate();
        passwordField = true;
    }

    public override bool Accept()
    {
        var secrets = new LoginSecrets(Password: curText);
        curText = "";
        Close(false);
        (Multiplayer.Client?.StateObj as ClientJoiningState)?.BeginLogin(username, LoginIntent.Login,
            LoginMode.Unspecified, secrets);
        return true;
    }

    public override void OnCloseButton()
    {
        Multiplayer.StopMultiplayerAndClearAllWindows();

        if (returnToServerBrowser)
            Find.WindowStack.Add(new ServerBrowser());
    }
}
