using MatBi.Core.Rights;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Admin;

/// <summary>What MatBi uses from other apps.</summary>
[Needs(Right.ManageConnections)]
public sealed class ConnectionsModel : PersonPage;
