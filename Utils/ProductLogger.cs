using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MelonLoader;
using S1API.Products;

namespace TheMixerMod.Utils
{
    public static class ProductLogger
    {
        public static void LogAllDiscoveredProducts()
        {
            var products = ProductManager.DiscoveredProducts;
            
            if (products == null || products.Length == 0)
            {
                MelonLogger.Msg("[ProductLogger] No discovered products found.");
                return;
            }
            
            MelonLogger.Msg($"[ProductLogger] Found {products.Length} discovered products. Logging details:");
            MelonLogger.Msg("====== PRODUCT CATALOG START ======");
            
            foreach (var product in products)
            {
                LogProductDetails(product);
            }
            
            MelonLogger.Msg("====== PRODUCT CATALOG END ======");
        }
        
        private static void LogProductDetails(ProductDefinition product)
        {
            if (product == null)
            {
                MelonLogger.Msg("[ProductLogger] NULL PRODUCT REFERENCE");
                return;
            }
            
            try
            {
                // Log basic properties first
                MelonLogger.Msg($"[ProductLogger] --- PRODUCT: {product.Name} (ID: {product.ID}) ---");
                MelonLogger.Msg($"[ProductLogger] Type: {product.GetType().Name}");
                MelonLogger.Msg($"[ProductLogger] Price: ${product.Price}");
                
                // Get all properties using reflection
                var properties = product.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
                
                foreach (var prop in properties.OrderBy(p => p.Name))
                {
                    try
                    {
                        var value = prop.GetValue(product);
                        string valueStr = FormatPropertyValue(value);
                        
                        // Skip logging properties that are null, empty collections, or basic properties already logged
                        if (valueStr != "null" && valueStr != "Empty Collection" && 
                            prop.Name != "Name" && prop.Name != "ID" && 
                            prop.Name != "Price" && prop.Name != "BasePrice" && 
                            prop.Name != "MarketValue")
                        {
                            MelonLogger.Msg($"[ProductLogger]   {prop.Name}: {valueStr}");
                        }
                    }
                    catch (Exception ex)
                    {
                        MelonLogger.Msg($"[ProductLogger]   {prop.Name}: [Error reading: {ex.Message}]");
                    }
                }
                
                // Log special type-specific properties
                if (product is WeedDefinition weedDef)
                {
                    MelonLogger.Msg($"[ProductLogger]   [Weed]");
                }
                else if (product is MethDefinition methDef)
                {
                    MelonLogger.Msg($"[ProductLogger]   [Meth]");
                }
                else if (product is CocaineDefinition cocaineDef)
                {
                    MelonLogger.Msg($"[ProductLogger]   [Cocaine]");
                }
                
                MelonLogger.Msg($"[ProductLogger] --- END PRODUCT: {product.Name} ---");
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[ProductLogger] Error logging product {product.Name}: {ex.Message}");
            }
        }
        
        private static string FormatPropertyValue(object value)
        {
            if (value == null)
                return "null";
                
            if (value is string str)
                return str.Length == 0 ? "Empty String" : str;
                
            if (value is ICollection<object> collection)
                return collection.Count == 0 ? "Empty Collection" : $"Collection with {collection.Count} items";
                
            if (value is Array array)
                return array.Length == 0 ? "Empty Array" : $"Array with {array.Length} items";
                
            return value.ToString();
        }
    }
} 