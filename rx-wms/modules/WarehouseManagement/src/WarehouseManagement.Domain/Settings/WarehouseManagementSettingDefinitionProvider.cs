using Volo.Abp.Settings;

namespace WarehouseManagement.Settings;

public class WarehouseManagementSettingDefinitionProvider : SettingDefinitionProvider
{
    public override void Define(ISettingDefinitionContext context)
    {
        context.Add(new SettingDefinition(WarehouseManagementSettings.InventoryRule, "{}")
            .WithProviders(GlobalSettingValueProvider.ProviderName));
    }
}
