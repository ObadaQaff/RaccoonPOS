using System.Text.Json.Serialization;
using RaccoonWarehouse.Domain.Settings;

namespace RaccoonWarehouse.Application.Service.Settings;

// Build-time generated JSON metadata for DashboardAppearance, so reading the saved
// appearance does not depend on reflection-based property creation at runtime.
[JsonSerializable(typeof(DashboardAppearance))]
internal sealed partial class DashboardAppearanceJsonContext : JsonSerializerContext
{
}
