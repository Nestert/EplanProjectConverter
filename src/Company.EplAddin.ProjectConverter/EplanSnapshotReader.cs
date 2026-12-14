using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Company.EplanProjectConverter.Core;
using Eplan.EplApi.Base;
using Eplan.EplApi.Base.Enums;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.Graphics;
using Eplan.EplApi.HEServices;

namespace Company.EplAddin.ProjectConverter
{
    internal static class EplanSnapshotReader
    {
        // EPLAN owns wrappers returned by accessors and queries. Disposing them may invalidate shared native handles.
        // Run on EPLAN's thread. No generation, write, global filters or persistent API handles.
        internal static ProjectSnapshot Capture(Project project, NativeModelIndex archive)
        {
            if (project == null || !project.IsValid || !project.IsOpen) throw new InvalidOperationException();
            var reader = new Reader(archive);
            var snapshot = reader.Result;
            snapshot.Diagnostics = delegate(string line) { ConverterLog.Info("snapshot.section", line); };
            using (var finder = new DMObjectsFinder(project))
            {
                snapshot.Read(SnapshotSection.Project, delegate { reader.ReadProject(project); });
                snapshot.Read(SnapshotSection.Pages, delegate
                {
                    foreach (var page in finder.GetPages(null))
                        reader.ReadPage(page);
                });
                snapshot.Read(SnapshotSection.Functions, delegate
                {
                    foreach (var function in finder.GetFunctions(null, true))
                    {
                        RequireValid(function);
                        if (function.IsTransient && function.IsTemplate) continue;
                        reader.ReadFunction(function);
                    }
                });
                snapshot.Read(SnapshotSection.Terminals, delegate { reader.ReadTerminals(finder); });
                snapshot.Read(SnapshotSection.Connections, delegate
                {
                    foreach (var connection in finder.GetConnections(null))
                    {
                        RequireValid(connection);
                        if (connection.IsTransient && connection.IsTemplate) continue;
                        reader.ReadConnection(connection);
                    }
                });
                snapshot.Read(SnapshotSection.Articles, delegate { reader.ReadArticles(project); });
                snapshot.Read(SnapshotSection.MasterData, delegate { reader.ReadMasterData(project); });
                snapshot.Read(SnapshotSection.Layout3D, delegate { reader.ReadLayout(project, finder); });
            }
            snapshot.Read(SnapshotSection.Documents, delegate { snapshot.AddFiles("DOC", project.DocumentDirectory); });
            snapshot.Read(SnapshotSection.Images, delegate { snapshot.AddFiles("Images", project.ImageDirectory); });
            return snapshot;
        }

        private static void RequireValid(StorableObject obj)
        {
            if (obj == null || !obj.IsValid) throw new InvalidDataException();
        }

        private static string Value(PropertyValue value)
        {
            if (value.IsEmpty) return null;
            var definition = value.Definition;
            if (definition.Type == PropertyDefinition.PropertyType.MultilangString)
                return value.ToMultiLangString().GetAsString();
            return value.ToString();
        }

        private static string Point(PointD point)
        {
            return ProjectSnapshot.Digest(point.X, point.Y);
        }

        private static string Position(Placement placement)
        {
            if (!placement.IsPlaced) return null;
            var page = placement.Page;
            return ProjectSnapshot.Digest(page == null ? null : page.Name, Point(placement.Location));
        }

        private static string TerminalKey(Function function)
        {
            if (function == null) return null;
            var terminal = function as Terminal;
            if (terminal == null || terminal.FunctionCategory == FunctionCategory.PLCTerminal)
                return ProjectSnapshot.Digest(function.Name, Position(function));
            var properties = terminal.Properties;
            return ProjectSnapshot.Digest(terminal.Name, Position(terminal), TerminalValue(properties, 20030),
                TerminalValue(properties, 20034));
        }

        // 20030 = designation, 20034 = level. Some terminal categories do not expose both properties.
        private static string TerminalValue(UniversalPropertyList properties, int number)
        {
            var id = (AnyPropertyId)number;
            return properties.Exists(id) ? ProjectSnapshot.Digest(true, Value(properties[id])) : ProjectSnapshot.Digest(false);
        }

        private static string Endpoint(SymbolReference symbol, Pin pin, out string label)
        {
            var function = symbol as Function;
            label = function == null ? (symbol == null ? "∅" : symbol.GetType().Name) : function.Name;
            if (pin != null) label += ":" + pin.Name;
            return ProjectSnapshot.Digest(symbol == null ? null : symbol.GetType().Name,
                function == null ? (symbol == null ? null : Position(symbol)) : TerminalKey(function),
                pin == null ? null : pin.Name, pin == null ? null : pin.Designation);
        }

        internal static string TransferConnection(Connection wire)
        {
            RequireValid(wire);
            var route = wire as Connection3D;
            if (route != null) return ProjectSnapshot.Digest("3D", RouteEnds(route));
            var definition = wire.FunctionDefinition;
            string ignored;
            return ProjectSnapshot.Digest("2D", Endpoint(wire.StartSymbolReference, wire.StartPin, out ignored),
                wire.StartIndex, Endpoint(wire.EndSymbolReference, wire.EndPin, out ignored), wire.EndIndex,
                wire.RepresentationType, wire.KindOfWire, definition == null ? null : (object)definition.Id);
        }

#if EPLAN2023
        private static void CheckRoutePoint(ProjectSnapshot snapshot, Connection3D route, bool start, Function3D placement)
        {
            if (placement == null) return;
            var positions = placement.ConnectionPointPositions;
            if (positions == null || positions.Length == 0) return;
            snapshot.UnresolvedRoutePoint(route.TypeIdentifier + "/" + route.ObjectIdentifier, start,
                placement.Name, placement.AreConnectionPointPositionsLocal, positions.Length);
        }
#endif

        private static string RouteEnds(Connection3D route, ProjectSnapshot review = null)
        {
            var start = route.StartObject;
            var end = route.EndObject;
            var first = route.StartConnectionPointPosition;
            var last = route.EndConnectionPointPosition;
#if EPLAN2023
            if (review != null)
            {
                if (first == null) CheckRoutePoint(review, route, true, start);
                if (last == null) CheckRoutePoint(review, route, false, end);
            }
#endif
            return ProjectSnapshot.Digest(first == null ? null : (object)first.Index, last == null ? null : (object)last.Index,
                first == null ? null : first.Name, last == null ? null : last.Name,
                start == null ? null : start.Name, end == null ? null : end.Name);
        }

        private sealed class Reader
        {
            private readonly NativeModelIndex _archive;

            internal Reader(NativeModelIndex archive)
            {
                _archive = archive;
            }

            internal readonly ProjectSnapshot Result = new ProjectSnapshot();
            private readonly Dictionary<int, string> _userProperties = new Dictionary<int, string>();
            private string _projectDirectory;

            internal void ReadProject(Project project)
            {
                _projectDirectory = project.ProjectDirectoryPath.TrimEnd('\\') + "\\";
                foreach (var definition in project.UserDefinedPropertyDefinitions)
                {
                    var id = definition.Id;
                    var name = definition.DisplayedName;
                    _userProperties.Add(id.AsInt, definition.IdentifyingName);
                    Result.Add("Пользовательское свойство", definition.IdentifyingName, name.GetAsString(),
                        definition.Type, definition.IsIndexed, definition.MaxIndex, definition.Category,
                        string.Join(",", definition.Usages.Select(t => t.ToString()).OrderBy(t => t, StringComparer.Ordinal)));
                }
                var p = project.Properties;
                Result.Add("Проект", "Свойства", project.TypeOfProject, Value(p.PROJ_INSTALLATIONNAME),
                    Value(p.PROJ_DRAWINGNUMBER), Value(p.PROJ_SOURCELANGUAGE), Value(p.PROJ_CUSTOMERNUMBER),
                    Value(p.PROJ_CUSTOMERNAME1), Value(p.PROJ_ENDCUSTOMERNAME1), UserValues(p));
                if (project.CanHaveArticleData) Parts("Проект", null, project.ArticleReferences);
            }

            // Translate project-specific property numbers to stable identifying names before comparison.
            private string UserValues(UniversalPropertyList properties)
            {
                if (_userProperties.Count == 0) return null;
                var entries = new List<string>();
                foreach (var id in properties.ExistingIds)
                {
                    string name;
                    if (!_userProperties.TryGetValue(id.AsInt, out name)) continue;
                    var definition = id.Definition;
                    var value = properties[id];
                    if (definition.IsIndexed && id.Index == 0)
                    {
                        foreach (var index in value.Indexes)
                            entries.Add(ProjectSnapshot.Digest(name, index, Value(value[index])));
                    }
                    else entries.Add(ProjectSnapshot.Digest(name, id.Index, Value(value)));
                }
                entries.Sort(StringComparer.Ordinal);
                return ProjectSnapshot.Digest(entries.ToArray());
            }

            internal void ReadPage(Page page)
            {
                RequireValid(page);
                string name = page.Name;
                var p = page.Properties;
                Result.Add("Страница", name, page.IdentifyingName, page.PageType, page.GridSize,
                    Value(p.PAGE_NOMINATIOMN), Value(p.PAGE_SCALE), Value(p.PAGE_FORMPLOT), Value(p.PAGE_FORMULAR), UserValues(p));
                ReadReport(name, page.ReportBlock, null);
                // AllPlacements flattens groups. Capture the page's report references and 3D views separately.
                foreach (var placement in page.AllFirstLevelPlacements)
                {
                    var embedded = placement as ReportBlockReference;
                    if (embedded != null)
                        ReadReport(name, embedded.ReportBlock, Point(embedded.Location));
                    var view = placement as ViewPlacement;
                    if (view != null)
                    {
                        var space = view.InstallationSpace;
                        Result.Add("Вид 3D", name, space == null ? null : space.Name, Point(view.Area.LowerLeft),
                            Point(view.Area.UpperRight), view.Scale, view.ViewDirection, view.ViewPlacementType, view.ViewStyle);
                    }
                }
                foreach (var placement in page.AllPlacements)
                    ReadPlacement(name, placement);
            }

            private void ReadReport(string name, ReportBlock report, string position)
            {
                if (report == null) return;
                Result.Add("Отчёт", name, position, report.Type, report.FormName, report.DeviceTag,
                    report.FilterSchemaName, report.SortSchemaName, report.FunctionFilterSchemaName,
                    report.FunctionSortSchemaName, report.FilterSchemaData, report.SortSchemaData,
                    report.FunctionFilterSchemaData, report.FunctionSortSchemaData);
            }

            private void ReadPlacement(string page, Placement placement)
            {
                RequireValid(placement);
                var fields = new List<object> { placement.GetType().Name, Point(placement.Location), placement.IsSetAsVisible };
                if (!(placement is Function) && _userProperties.Count > 0)
                    fields.Add(UserValues(placement.Properties));
                var graphic = placement as GraphicalPlacement;
                if (graphic != null)
                {
                    var pen = graphic.Pen;
                    var layer = graphic.Layer;
                    fields.Add(layer == null ? null : layer.Name);
                    fields.Add(pen != null);
                    if (pen != null) fields.AddRange(new object[] { pen.ColorId, pen.Width, pen.StyleId });
                }
                var symbol = placement as SymbolReference;
                if (symbol != null)
                {
                    var variant = symbol.SymbolVariant;
                    if (variant != null)
                        fields.AddRange(new object[] { variant.SymbolLibraryName,
                            variant.SymbolName, variant.VariantNr });
                    var function = symbol as FunctionBase;
                    if (function != null) fields.Add(function.Name);
                    foreach (var property in symbol.PropertyPlacements)
                    {
                        var id = property.DisplayedProperty;
                        string key;
                        if (!_userProperties.TryGetValue(id.AsInt, out key)) key = id.AsString;
                        Result.Add("Размещение свойства", page, ProjectSnapshot.Digest(fields.ToArray()), key, id.Index,
                            Point(property.Location), property.Height, property.Rotation, property.Justification);
                    }
                }
                var line = placement as Line;
                if (line != null) fields.AddRange(new object[] { Point(line.StartPoint), Point(line.EndPoint), line.StartArrow, line.EndArrow });
                var polyline = placement as PolyLine;
                if (polyline != null)
                {
                    fields.Add(polyline.Closed);
                    fields.Add(polyline.IsSurfaceFilled);
                    for (int i = 0; i < polyline.NumberOfPoints; i++)
                    {
                        fields.Add(Point(polyline.GetPointAt(i)));
                        fields.Add(polyline.GetBulgeAt(i));
                    }
                }
                var arc = placement as Arc;
                if (arc != null) fields.AddRange(new object[] { arc.Kind, arc.Radius, arc.FirstRadius, arc.SecondRadius,
                    arc.StartAngle, arc.EndAngle, arc.ElipseAngle, arc.IsSurfaceFilled, arc.Sector });
                var rectangle = placement as Rectangle;
                if (rectangle != null) fields.AddRange(new object[] { rectangle.Width, rectangle.Height, rectangle.Angle, rectangle.IsSurfaceFilled });
                var image = placement as Image;
                if (image != null) fields.Add(RelativeName(image.FileName));
                var dimension = placement as DimensionItem;
                if (dimension != null)
                    fields.AddRange(new object[] { Point(dimension.FirstPoint), Point(dimension.SecondPoint),
                        Point(dimension.EndPoint), dimension.DimensionCalculated,
                        dimension.DimensionCalculated ? null : dimension.DimensionText, dimension.DimensionUnit,
                        dimension.DimensionPrecision, dimension.DimensionPrefix, dimension.DimensionSuffix });
                var circle = placement as DimensionCircle;
                if (circle != null)
                    fields.AddRange(new object[] { circle.DimensionCalculated, circle.DimensionCalculated ? null : circle.DimensionText,
                        circle.DimensionUnit, circle.TextHeight });
                var macro = placement as MacroBox;
                if (macro != null) fields.AddRange(new object[] { RelativeName(macro.MacroName), macro.Variant, macro.RepresentationType });
                var macroEntry = placement as MacroEntry;
                if (macroEntry != null) fields.AddRange(new object[] { RelativeName(macroEntry.MacroName), macroEntry.MacroVariant });
                // Page.AllPlacements already flattens the page. Generated blocks may have no
                // accessible DXF name or SubPlacements. ViewPart additionally references a 3D object.
                var viewPart = placement as ViewPart;
                if (viewPart != null)
                {
                    // Source throws for a ViewPart whose connection is already absent
                    // in the backup. Both closed copies must preserve the exact R2708,
                    // parent, drawing block and missing status for this same part.
                    string key = viewPart.TypeIdentifier + "/" + viewPart.ObjectIdentifier;
                    var missing = _archive == null ? null : _archive.MissingViewSource(key);
                    if (missing != null)
                    {
                        fields.Add("UnresolvedViewConnection");
                        fields.Add(key);
                        fields.Add(missing);
                    }
                    else
                    {
                        var source = viewPart.Source;
                        var model = source as Function3D;
                        fields.Add(source == null ? null : source.GetType().Name);
                        fields.Add(model == null ? null : model.Name);
                    }
                    fields.Add(viewPart.PropertyPlacements.Length);
                }
                var holder = placement as PlaceHolder;
                if (holder != null)
                {
                    fields.Add(holder.Name);
                    foreach (string variable in holder.VariableNames)
                    {
                        fields.Add(variable);
                        for (int i = 0; i < holder.NumberOfRecords; i++)
                        {
                            string record = holder.get_NameOfRecord(i);
                            fields.Add(record);
                            fields.Add(holder.get_Value(record, variable));
                        }
                    }
                }
                var link = placement as HyperLink;
                if (link != null) fields.Add(RelativeName(link.Link));
                var potential = placement as PotentialDefinition;
                if (potential != null) fields.AddRange(new object[] { potential.PotentialName, potential.SignalName });
                var interruption = placement as InterruptionPoint;
                if (interruption != null) fields.Add(interruption.IsStarSource);
                var text = placement as TextBase;
                if (text != null)
                {
                    var font = text.Font;
                    var contents = text.Contents;
                    fields.AddRange(new object[] { contents.GetAsString(), text.Height, text.Rotation, text.Justification,
                        text.LanguageMode, text.TextColorId, font.Name, font.Bold, font.Italic, font.Underline });
                }
                Result.Add(text == null ? "Размещение" : "Текст", page, fields.ToArray());
            }

            private string RelativeName(string path)
            {
                return path != null && path.StartsWith(_projectDirectory, StringComparison.OrdinalIgnoreCase)
                    ? path.Substring(_projectDirectory.Length) : path;
            }

            internal void ReadFunction(Function function)
            {
                // Definition points inherit Function but have their own property list and no device tag.
                var point = function as ConnectionDefinitionPoint;
                if (point != null)
                {
                    var details = point.Properties;
                    Result.Add("Точка определения", point.Page == null ? null : point.Page.Name,
                        Position(point), point.KindOfWire, Value(details.CONNECTION_DESIGNATION),
                        Value(details.CONNECTION_WIRENUMBER), Value(details.CONNECTION_WIRECROSSSECTION), UserValues(details));
                    return;
                }
                string tag = function.Name;
                string pos = TerminalKey(function);
                var p = function.Properties;
                var definition = function.FunctionDefinition;
                Result.Add(function.FunctionCategory == FunctionCategory.Cable ? "Кабель" : "Функция",
                    tag, pos, function.VisibleName, function.IsMainFunction, function.ManualPlacementType,
                    function.FunctionCategory, definition == null ? null : (object)definition.Id,
                    Value(p.FUNC_FULLNAME), Value(p.FUNC_FULLDEVICETAG), Value(p.FUNC_IDENTDEVICETAG),
                    Value(p.FUNC_TEXT_AUTOMATIC), UserValues(p));
                if (function.FunctionCategory == FunctionCategory.PLCTerminal)
                    Result.Add("ПЛК", tag, pos, Value(p.FUNC_PLCCPU_INDIRECT), Value(p.FUNC_PLCADDRESS),
                        Value(p.FUNC_PLCSYMBOLICADDRESS_AUTOMATIC));
                if (function is PLC)
                    Result.Add("Карта ПЛК", tag, pos, Value(p.FUNC_PLCCPU), Value(p.FUNC_PLCSTATIONNAME),
                        Value(p.FUNC_PLCCONFIGURATIONPROJECT), Value(p.FUNC_PLCRACK));
                if (function.FunctionCategory == FunctionCategory.Cable)
                    Result.Add("Параметры кабеля", tag, pos, Value(p.FUNC_CABLEWIRECOUNT),
                        Value(p.FUNC_CABLELENGTH), Value(p.FUNC_CABLEWIRECOUNTANDCROSSSECTION));
                int index = 0;
                foreach (var pin in function.Pins)
                    Result.Add("Вывод", tag, pos, index++, pin.Name, pin.Designation, pin.Type, pin.IsExtern, pin.Signal);
                if (function.CanHaveArticleData) Parts(tag, pos, function.ArticleReferences);
            }

            internal void ReadTerminals(DMObjectsFinder finder)
            {
                foreach (var strip in finder.GetTerminalStrips(null))
                {
                    RequireValid(strip);
                    Result.Add("Клеммник", strip.Name, Position(strip), strip.VisibleName);
                    // Only Bridges_Split distinguishes vertical links within multi-level terminals.
                    foreach (var bridge in strip.Bridges_Split)
                    {
                        var segments = new List<string>();
                        foreach (var segment in bridge.BridgeSegments)
                        {
                            var wire = segment.Conn;
                            var start = wire.StartSymbolReference;
                            var end = wire.EndSymbolReference;
                            var source = wire.StartPin;
                            var target = wire.EndPin;
                            string ignored;
                            segments.Add(ProjectSnapshot.Digest(segment.Kind, segment.Type,
                                Endpoint(start, source, out ignored), Endpoint(end, target, out ignored)));
                        }
                        segments.Sort(StringComparer.Ordinal);
                        Result.Add("Перемычка", strip.Name, bridge.Kind, bridge.Type, bridge.IsVertical,
                            ProjectSnapshot.Digest(segments.ToArray()));
                    }
                }
                foreach (var terminal in finder.GetTerminals(null))
                {
                    RequireValid(terminal);
                    // PLC connection points share the Terminal class but have no terminal strip.
                    if (terminal.FunctionCategory == FunctionCategory.PLCTerminal) continue;
                    var strip = terminal.TerminalStrip;
                    var parent = terminal.ParentFunction;
                    Result.Add("Клемма", terminal.Name, TerminalKey(terminal), terminal.IsMainTerminal,
                        strip == null ? null : strip.Name, TerminalKey(parent));
                }
            }

            internal void ReadConnection(Connection wire)
            {
                var route3D = wire as Connection3D;
                if (route3D != null)
                {
                    var a3 = route3D.StartObject;
                    var b3 = route3D.EndObject;
                    string name = (a3 == null ? "∅" : a3.Name) + " → " + (b3 == null ? "∅" : b3.Name);
                    var fields = route3D.Properties;
                    var hash = ProjectSnapshot.Digest(Value(fields.CONNECTION_DESIGNATION),
                        Value(fields.CONNECTION_WIRENUMBER), Value(fields.CONNECTION_WIRECROSSSECTION), UserValues(fields));
                    ReadRoute(route3D, name, hash);
                    if (route3D.CanHaveArticleData) Parts(name, hash, route3D.ArticleReferences);
                    return;
                }
                var start = wire.StartSymbolReference;
                var end = wire.EndSymbolReference;
                var source = wire.StartPin;
                var target = wire.EndPin;
                var p = wire.Properties;
                string from, to;
                string a = Endpoint(start, source, out from);
                string b = Endpoint(end, target, out to);
                string label = from + " → " + to;
                string key = ProjectSnapshot.Digest(a, b, wire.StartIndex, wire.EndIndex, wire.RepresentationType,
                    wire.KindOfWire, wire.IsPlaced, CableAssignment(wire), Value(p.CONNECTION_DESIGNATION),
                    Value(p.CONNECTION_SOURCE), Value(p.CONNECTION_DESTINATION),
                    Value(p.CONNECTION_WIRENUMBER), Value(p.CONNECTION_CABLEWIRE_PAIRINDEX),
                    Value(p.CONNECTION_WIRECROSSSECTION), Value(p.CONNECTION_AUTO_WIRECROSSSECTION_UNIT),
                    Value(p.CONNECTION_WIRELENGTH), UserValues(p));
                Result.Add("Соединение", label, key);
                foreach (var potential in wire.PotentialDefinitions)
                    Result.Add("Потенциал", label, key, potential.PotentialName, potential.SignalName, Position(potential));
                var route = wire.Connection3D;
                if (route != null) ReadRoute(route, label, key);
                if (wire.CanHaveArticleData) Parts(label, key, wire.ArticleReferences);
            }

            // Connection.CableDefinitionLine throws when multiple definition points belong to one wire.
            private static string CableAssignment(Connection wire)
            {
                var points = new List<string>();
                foreach (var point in wire.ConnectionDefPoints)
                {
                    var cable = point.KindOfWire == Connection.Enums.KindOfWire.Cable ? point.CableDefinitionLine : null;
                    points.Add(ProjectSnapshot.Digest(Position(point), point.KindOfWire, cable == null ? null : cable.Name));
                }
                points.Sort(StringComparer.Ordinal);
                var names = wire.KindOfWire == Connection.Enums.KindOfWire.Cable ? wire.CableNameParts : null;
                return ProjectSnapshot.Digest(wire.KindOfWire, names == null ? null : Value(names.FUNC_FULLDEVICETAG),
                    ProjectSnapshot.Digest(points.ToArray()));
            }

            private void ReadRoute(Connection3D route, string label, string key)
            {
                var data = new List<object> { key, route.IsRouted, route.RoutingType,
                    RouteEnds(route, _archive == null ? null : Result) };
                if (route.IsRouted)
                    foreach (var point in route.RoutePoints)
                        data.AddRange(new object[] { point.X, point.Y, point.Z });
                Result.Add("Маршрут 3D", label, data.ToArray());
            }

            private void Parts(string label, string owner, ArticleReference[] parts)
            {
                foreach (var part in parts)
                {
                    var p = part.Properties;
                    Result.Add("Назначенное изделие", label, owner, part.ReferencePos, part.PartNr, part.VariantNr, part.Count, UserValues(p));
                }
            }

            internal void ReadArticles(Project project)
            {
                foreach (var article in project.Articles)
                {
                    var p = article.Properties;
                    RequireValid(article);
                    Result.Add("Изделие", article.PartNr, article.VariantNr, Value(p.ARTICLE_MANUFACTURER),
                        Value(p.ARTICLE_TYPENR), Value(p.ARTICLE_DESCR1), Value(p.ARTICLE_DESCR2), Value(p.ARTICLE_DESCR3), UserValues(p));
                }
            }

            internal void ReadMasterData(Project project)
            {
                using (var masterdata = new Masterdata())
                    foreach (string entry in masterdata.get_ProjectEntries(project))
                        Result.Add("Основные данные", RelativeName(entry));
                foreach (var library in project.SymbolLibraries)
                {
                    string name = library.Name;
                    Result.Add("Библиотека символов", name);
                    foreach (var symbol in library.Symbols)
                    {
                        string symbolName = symbol.Name;
                        Result.Add("Символ", name, symbolName, symbol.Type);
                        foreach (var variant in symbol.Variants)
                            Result.Add("Вариант символа", name, symbolName, variant.VariantNr);
                    }
                }
                foreach (var layer in project.LayerTable.Layers)
                {
                    var pen = layer.Pen;
                    Result.Add("Слой", layer.Name, layer.isPrinted, layer.isVisible, layer.Is3D,
                        layer.TextHeight, layer.TextRotation, pen == null ? null : ProjectSnapshot.Digest(pen.StyleId, pen.Width, pen.ColorId));
                }
            }

            private static Mesh TryMesh(Function3D part)
            {
                // 2023 may report IsMeshCreated but fail in the native accessor.
                try { return part.Mesh; }
                catch (NullReferenceException) { return null; }
            }

            private static string RoutingGeometry(RoutingSegment segment)
            {
                var start = segment.StartVertex;
                var end = segment.EndVertex;
                var routes = segment.RoutedConnections.Select(connection =>
                {
                    var source = connection.StartObject;
                    var target = connection.EndObject;
                    return ProjectSnapshot.Digest(source == null ? null : source.Name, target == null ? null : target.Name,
                        Value(connection.Properties.CONNECTION_DESIGNATION), Value(connection.Properties.CONNECTION_WIRENUMBER));
                }).OrderBy(value => value, StringComparer.Ordinal);
                var data = new List<object> { start.X, start.Y, start.Z, end.X, end.Y, end.Z,
                    segment.GeometricalLength, ProjectSnapshot.Digest(routes.ToArray()) };
                var spline = segment as RoutingSpline;
                if (spline != null)
                {
                    foreach (var points in new[] { spline.PointsOnSpline, spline.Gradients, spline.Spline })
                    {
                        data.Add(points.Length);
                        foreach (var point in points)
                            data.AddRange(new object[] { point.X, point.Y, point.Z });
                    }
                    foreach (var weight in spline.Weights) data.Add(weight);
                }
                return ProjectSnapshot.Digest(data.ToArray());
            }

            // Face enumeration can change between exports. Preserve vertex order within each face.
            private static string MeshDigest(Mesh mesh)
            {
                var faces = new List<string>();
                uint count = mesh.FaceCount;
                for (uint i = 0; i < count; ++i)
                {
                    var vertices = new List<object>();
                    foreach (var point in mesh.get_FacePoints(i))
                        vertices.AddRange(new object[] { point.X, point.Y, point.Z });
                    faces.Add(ProjectSnapshot.Digest(vertices.ToArray()));
                }
                faces.Sort(StringComparer.Ordinal);
                return ProjectSnapshot.Digest(faces.ToArray());
            }

            internal void ReadLayout(Project project, DMObjectsFinder finder)
            {
                int missing = 0;
                foreach (var space in project.InstallationSpaces)
                    Result.Add("Пространство", space.Name, space.VisibleName);
                foreach (var placement in finder.GetPlacements3D(null))
                {
                    var space = placement.InstallationSpace;
                    var props = placement.Properties;
                    RequireValid(placement);
                    var part = placement as Function3D;
                    string label = part == null ? placement.GetType().Name : part.Name;
                    var m = placement.AbsoluteTransformation;
                    var box = placement.GetBoundingBox(false);
                    string geometry = null;
                    var segment = placement as RoutingSegment;
                    var line = placement as AuxiliaryLine;
                    if (line != null)
                    {
                        var start = line.StartPoint;
                        var end = line.EndPoint;
                        geometry = ProjectSnapshot.Digest(start.X, start.Y, start.Z, end.X, end.Y, end.Z, line.Length);
                    }
                    else if (segment != null)
                    {
                        // A routing segment is defined by its two vertices. Its generated visual
                        // representation reports IsMeshCreated but has no readable Function3D.Mesh.
                        geometry = RoutingGeometry(segment);
                    }
                    else if (placement.IsMeshCreated)
                    {
                        var mesh = part == null ? null : TryMesh(part);
                        if (mesh == null)
                        {
                            // Rebind only within this open project. Never compare or persist native IDs.
                            var fresh = StorableObject.FromStringIdentifier(placement.ToStringIdentifier()) as Function3D;
                            if (fresh != null && fresh.IsValid) mesh = TryMesh(fresh);
                        }
                        if (mesh != null) geometry = MeshDigest(mesh);
                        else
                        {
                            if (missing == 0) Result.Diagnostics("Layout3D mesh unavailable " + placement.GetType().Name);
                            missing++;
                        }
                    }
                    string key = ProjectSnapshot.Digest(space == null ? null : space.Name, placement.GetType().Name,
                        placement.IsHidden, m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33,
                        m.OffsetX, m.OffsetY, m.OffsetZ, box.X, box.Y, box.Z, box.SizeX, box.SizeY, box.SizeZ,
                        UserValues(props), geometry);
                    Result.Add("3D", label, key);
                    if (part != null && part.CanHaveArticleData) Parts(label, key, part.ArticleReferences);
                }
                if (missing > 0)
                {
                    Result.Diagnostics("Layout3D missing meshes " + missing);
                    throw new InvalidDataException("Недоступны сетки 3D.");
                }
            }
        }
    }
}
