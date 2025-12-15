using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Bricscad.ApplicationServices;
using Bricscad.EditorInput;
using Teigha.DatabaseServices;
using Teigha.Runtime;
using Teigha.Geometry;

public class LineTypeMapping
{
    public string TargetType { get; set; }
    public List<string> SourceTypes { get; set; }
}

public class LineTypeMappingsClass
{
    public List<LineTypeMapping> LineTypeMappings { get; set; }
}

public class ConvertLineTypesClass
{
    [CommandMethod("CONVERTLINETYPES")]
    public static void ConvertLineTypesInDrawing()
    {
        Document doc = Application.DocumentManager.MdiActiveDocument;
        Database db = doc.Database;
        Editor ed = doc.Editor;

        try
        {

            string configPath = FindFileInAcadSupportPaths("LineTypeMappings.json");

            if (string.IsNullOrEmpty(configPath))
            {
                ed.WriteMessage($"\nConfiguration file not found in BricsCAD support paths.");
                return;
            }

            // Загружаем конвертер
            var converter = new LineTypeConverter(configPath);

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                // Получаем таблицу типов линий
                LinetypeTable ltTable = tr.GetObject(db.LinetypeTableId, OpenMode.ForRead) as LinetypeTable;

                // 1. ЗАГРУЖАЕМ ВСЕ ЦЕЛЕВЫЕ ТИПЫ ЛИНИЙ ЗАРАНЕЕ
                var allTargetTypes = converter.GetAllTargetTypes();
                foreach (string targetType in allTargetTypes)
                {
                    if (!ltTable.Has(targetType))
                    {
                        try
                        {
                            db.LoadLineTypeFile(targetType, "GOST 2.303-68.lin");
                            ed.WriteMessage($"\nPre-loaded linetype '{targetType}' from file.");
                        }
                        catch (System.Exception ex)
                        {
                            ed.WriteMessage($"\nFailed to pre-load linetype '{targetType}': {ex.Message}");
                        }
                    }
                }

                // Обновляем ссылку на таблицу после загрузки
                ltTable = tr.GetObject(db.LinetypeTableId, OpenMode.ForRead) as LinetypeTable;

                int convertedCount = 0;
                int layerConvertedCount = 0;

                // 2. ОБРАБАТЫВАЕМ СЛОИ
                LayerTable layerTable = tr.GetObject(db.LayerTableId, OpenMode.ForRead) as LayerTable;
                foreach (ObjectId layerId in layerTable)
                {
                    LayerTableRecord layer = tr.GetObject(layerId, OpenMode.ForRead) as LayerTableRecord;
                    if (layer != null)
                    {
                        // Получаем текущий тип линии слоя
                        ObjectId currentLinetypeId = layer.LinetypeObjectId;
                        if (!currentLinetypeId.IsNull)
                        {
                            LinetypeTableRecord currentLinetype = tr.GetObject(currentLinetypeId, OpenMode.ForRead) as LinetypeTableRecord;
                            string originalType = currentLinetype.Name;

                            if (converter.TryConvertLineType(originalType, out string newType) && newType != originalType)
                            {
                                if (ltTable.Has(newType))
                                {
                                    ObjectId newLinetypeId = ltTable[newType];
                                    layer.UpgradeOpen();
                                    layer.LinetypeObjectId = newLinetypeId;
                                    layerConvertedCount++;
                                    ed.WriteMessage($"\nLayer '{layer.Name}': '{originalType}' -> '{newType}'");
                                }
                                else
                                {
                                    ed.WriteMessage($"\nTarget linetype '{newType}' not found for layer '{layer.Name}'.");
                                }
                            }
                        }
                    }
                }

                // 3. ОБРАБАТЫВАЕМ ОБЪЕКТЫ В БЛОКАХ
                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                foreach (ObjectId btrId in bt)
                {
                    BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
                    foreach (ObjectId entId in btr)
                    {
                        Entity ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                        if (ent != null && !string.IsNullOrEmpty(ent.Linetype))
                        {
                            string originalType = ent.Linetype;
                            if (converter.TryConvertLineType(originalType, out string newType) && newType != originalType)
                            {
                                if (ltTable.Has(newType))
                                {
                                    ent.UpgradeOpen();
                                    ent.Linetype = newType;
                                    ent.LinetypeScale = 1;
                                    convertedCount++;
                                }
                                else
                                {
                                    ed.WriteMessage($"\nTarget linetype '{newType}' not found for object.");
                                }
                            }
                        }
                    }
                }

                tr.Commit();
                ed.WriteMessage($"\nConversion completed. {layerConvertedCount} layers and {convertedCount} objects converted.");
            }
        }
        catch (System.Exception ex)
        {
            ed.WriteMessage($"\nError: {ex.Message}");
        }
    }

    // Метод для поиска файла в путях поддержки BricsCAD
    private static string FindFileInAcadSupportPaths(string fileName)
    {
        try
        {
            // Получаем пути поддержки из переменной окружения ACAD
            string acadPaths = Application.GetSystemVariable("SRCHPATH") as string;
            
            if (!string.IsNullOrEmpty(acadPaths))
            {
                // Разделяем пути по точке с запятой
                string[] searchPaths = acadPaths.Split(new char[] { ';' }, 
                    StringSplitOptions.RemoveEmptyEntries);
                
                // Ищем файл в каждом пути
                foreach (string path in searchPaths)
                {
                    string fullPath = Path.Combine(path.Trim(), fileName);
                    if (File.Exists(fullPath))
                    {
                        return fullPath;
                    }
                }
            }
        }
        catch
        {
            // Если что-то пошло не так, используем fallback
        }
        
        // Fallback: ищем рядом с DLL
        string assemblyDir = Path.GetDirectoryName(
            System.Reflection.Assembly.GetExecutingAssembly().Location);
        string fallbackPath = Path.Combine(assemblyDir, fileName);
        
        return File.Exists(fallbackPath) ? fallbackPath : null;
    }
}


public class LineTypeConverter
{
    private readonly Dictionary<string, string> _mappingDictionary;
    private readonly HashSet<string> _targetTypes;

    public LineTypeConverter(string jsonFilePath)
    {
        if (string.IsNullOrEmpty(jsonFilePath))
            throw new ArgumentException("Path to JSON file cannot be null or empty", nameof(jsonFilePath));
        
        if (!File.Exists(jsonFilePath))
            throw new FileNotFoundException($"JSON file not found: {jsonFilePath}");

        // Загружаем и парсим JSON с помощью Newtonsoft.Json
        var jsonContent = File.ReadAllText(jsonFilePath);
        var mappings = JsonConvert.DeserializeObject<LineTypeMappingsClass>(jsonContent);

        if (mappings?.LineTypeMappings == null)
            throw new InvalidOperationException("Invalid JSON structure or empty mappings");

        // Создаем словарь для быстрого поиска и множество целевых типов
        _mappingDictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _targetTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        
        foreach (var mapping in mappings.LineTypeMappings)
        {
            _targetTypes.Add(mapping.TargetType);
            foreach (var sourceType in mapping.SourceTypes)
            {
                // Добавляем все варианты написания с приведением к нижнему регистру для case-insensitive поиска
                _mappingDictionary[sourceType.Trim()] = mapping.TargetType;
            }
        }
    }

    public string ConvertLineType(string sourceLineType)
    {
        if (string.IsNullOrEmpty(sourceLineType))
            return sourceLineType;

        var trimmedSource = sourceLineType.Trim();
        
        // Ищем точное совпадение (case-insensitive)
        if (_mappingDictionary.TryGetValue(trimmedSource, out var targetType))
        {
            return targetType;
        }

        // Если точного совпадения нет, возвращаем исходный тип
        return sourceLineType;
    }

    public bool TryConvertLineType(string sourceLineType, out string targetType)
    {
        targetType = sourceLineType;
        
        if (string.IsNullOrEmpty(sourceLineType))
            return false;

        var trimmedSource = sourceLineType.Trim();
        return _mappingDictionary.TryGetValue(trimmedSource, out targetType);
    }

    // Метод для получения всех целевых типов линий
    public HashSet<string> GetAllTargetTypes()
    {
        return new HashSet<string>(_targetTypes, StringComparer.OrdinalIgnoreCase);
    }

    // Метод для получения всех доступных маппингов
    public Dictionary<string, string> GetAllMappings()
    {
        return new Dictionary<string, string>(_mappingDictionary);
    }
}