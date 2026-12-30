using System.Text.Json;
using AspxCompat.Inventory;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/AspxCompat.Inventory -- <application-directory>");
    return 2;
}

var inventory = InventoryScanner.Scan(args[0]);
Console.WriteLine(JsonSerializer.Serialize(inventory, new JsonSerializerOptions { WriteIndented = true }));
return 0;
