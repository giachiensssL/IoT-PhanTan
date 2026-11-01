using Microsoft.AspNetCore.SignalR;

namespace IoTMonitoring.Web.Hubs;

public class SensorHub : Hub
{
    public override Task OnConnectedAsync()
        => Groups.AddToGroupAsync(Context.ConnectionId, "Dashboard");
}
