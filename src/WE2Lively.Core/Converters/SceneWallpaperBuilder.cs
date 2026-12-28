using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WE2Lively.Core.Models;
using WE2Lively.Core.Pkg;

namespace WE2Lively.Core.Converters;

/// <summary>
/// Converts Wallpaper Engine <c>type: "scene"</c> (<c>scene.pkg</c> / <c>scene.json</c>) wallpapers
/// into a data-driven WebGL2 + Canvas2D Lively Wallpaper package.
/// </summary>
public static partial class SceneWallpaperBuilder
{
    public static ConversionResult Build(
        string sourceDir,
        WeProject project,
        ConversionOptions options,
        string stagingDir,
        IList<string> notes,
        IList<string> warnings)
    {
        var pkgFiles = LoadSceneFiles(sourceDir, project, notes, warnings);
        if (!pkgFiles.TryGetValue("scene.json", out byte[]? sceneJsonBytes))
        {
            return new ConversionResult
            {
                Success = false,
                Title = project.Title,
                SourceType = WeWallpaperType.Scene,
                ErrorMessage = "Could not find scene.json inside scene.pkg or source folder."
            };
        }

        // 1. Extract and decode all assets (.tex, fonts, audio)
        var texMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var texSizes = new Dictionary<string, (int W, int H)>(StringComparer.OrdinalIgnoreCase);
        var decodedPngCandidates = new List<string>();
        var fontsList = new JsonArray();
        string? embeddedAudioRel = null;
        int extractedCount = 0;

        string texOutRoot = Path.Combine(stagingDir, "assets", "tex");
        string fontOutRoot = Path.Combine(stagingDir, "fonts");
        Directory.CreateDirectory(texOutRoot);
        Directory.CreateDirectory(fontOutRoot);

        foreach (var (pkgPath, bytes) in pkgFiles)
        {
            string ext = Path.GetExtension(pkgPath).ToLowerInvariant();
            if (ext == ".tex")
            {
                try
                {
                    DecodedTexture decoded = TexDecoder.Decode(bytes);
                    string safeName = SanitizeAssetName(Path.GetFileNameWithoutExtension(pkgPath)) + decoded.SuggestedExtension;
                    string outFile = GetUniqueFilePath(texOutRoot, safeName);
                    File.WriteAllBytes(outFile, decoded.Bytes);

                    string relWeb = Path.GetRelativePath(stagingDir, outFile).Replace('\\', '/');
                    RegisterTexLookupKeys(texMap, texSizes, pkgPath, relWeb, decoded.Width, decoded.Height);
                    if (decoded.Kind == DecodedTextureKind.Png && decoded.Width >= 256)
                        decodedPngCandidates.Add(outFile);
                    extractedCount++;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Could not decode texture '{pkgPath}': {ex.Message}");
                }
            }
            else if (ext is ".otf" or ".ttf" or ".woff" or ".woff2")
            {
                string fontFile = GetUniqueFilePath(fontOutRoot, Path.GetFileName(pkgPath));
                File.WriteAllBytes(fontFile, bytes);
                string relFont = Path.GetRelativePath(stagingDir, fontFile).Replace('\\', '/');
                string family = Path.GetFileNameWithoutExtension(pkgPath);
                fontsList.Add(new JsonObject
                {
                    ["family"] = family,
                    ["url"] = relFont,
                    ["sourcePath"] = pkgPath
                });
                extractedCount++;
            }
            else if (ext is ".mp3" or ".ogg" or ".wav" or ".m4a" or ".flac")
            {
                if (embeddedAudioRel is null)
                {
                    string audioDir = Path.Combine(stagingDir, "assets");
                    Directory.CreateDirectory(audioDir);
                    string dst = Path.Combine(audioDir, "bgm" + ext);
                    File.WriteAllBytes(dst, bytes);
                    embeddedAudioRel = "assets/bgm" + ext;
                    notes.Add($"Extracted embedded audio '{pkgPath}' to '{embeddedAudioRel}'.");
                }
            }
        }

        // Also check loose audio files in sourceDir if none inside scene.pkg
        if (embeddedAudioRel is null)
        {
            string? looseAudio = Directory.GetFiles(sourceDir, "*.*", SearchOption.AllDirectories)
                .FirstOrDefault(f => Path.GetExtension(f).ToLowerInvariant() is ".mp3" or ".ogg" or ".wav" or ".m4a");
            if (looseAudio is not null)
            {
                embeddedAudioRel = AudioExtractor.AttachAudio(looseAudio, Path.Combine(stagingDir, "assets"), notes, warnings);
            }
        }

        // Optional external audio/showcase override from user
        if (!string.IsNullOrWhiteSpace(options.ExtraAudioOrVideoPath))
        {
            string? extAudio = AudioExtractor.AttachAudio(
                options.ExtraAudioOrVideoPath,
                Path.Combine(stagingDir, "assets"),
                notes,
                warnings);
            if (extAudio is not null) embeddedAudioRel = extAudio;
        }

        // 2. Parse scene.json into scene-config.json
        using var sceneDoc = JsonDocument.Parse(sceneJsonBytes, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        var sceneRoot = sceneDoc.RootElement;

        var sceneConfig = BuildSceneConfig(
            sceneRoot,
            project,
            pkgFiles,
            texMap,
            texSizes,
            fontsList,
            embeddedAudioRel,
            options,
            warnings,
            notes);

        LivelyPackageWriter.WriteJson(Path.Combine(stagingDir, "scene-config.json"), sceneConfig);

        // 3. Copy runtime host files
        TemplateLoader.CopyTo("scene-index.html", Path.Combine(stagingDir, "index.html"));
        TemplateLoader.CopyTo("scene-style.css", Path.Combine(stagingDir, "scene-style.css"));
        TemplateLoader.CopyTo("scene-runtime.js", Path.Combine(stagingDir, "scene-runtime.js"));

        // 4. Write LivelyProperties.json and LivelyInfo.json
        bool hasClock = sceneConfig["texts"]?.AsArray().Any(t =>
            t?["mode"]?.GetValue<string>() is "clock" or "day" or "date") == true;
        bool hasAudioReactive = project.SupportsAudioProcessing || embeddedAudioRel is not null;

        var propsObj = LivelyPropertyMapper.Map(
            project,
            includeAudioControls: embeddedAudioRel is not null,
            autoPlaySound: options.AutoPlaySound,
            defaultVolumePercent: options.DefaultVolumePercent,
            includeAudioSensitivity: hasAudioReactive,
            useShimAudioKeys: false,
            warnings: warnings);

        if (hasClock)
        {
            if (!propsObj.ContainsKey("use24hFormat"))
            {
                propsObj["use24hFormat"] = new JsonObject
                {
                    ["type"] = "checkbox",
                    ["value"] = false,
                    ["text"] = "24-Hour Clock"
                };
            }
            if (!propsObj.ContainsKey("showSeconds"))
            {
                propsObj["showSeconds"] = new JsonObject
                {
                    ["type"] = "checkbox",
                    ["value"] = false,
                    ["text"] = "Show Seconds"
                };
            }
        }

        if (propsObj.Count > 0)
        {
            LivelyPackageWriter.WriteJson(Path.Combine(stagingDir, "LivelyProperties.json"), propsObj);
        }

        LivelyPackageWriter.CopyPreviewAssets(sourceDir, project, stagingDir, notes);
        string livelyInfoPath = Path.Combine(stagingDir, "LivelyInfo.json");
        string args = hasAudioReactive ? "--audio --pause-event true" : "--pause-event true";
        var livelyInfo = LivelyPackageWriter.CreateLivelyInfo(project, livelyType: 1, entryFile: "index.html", arguments: args);
        LivelyPackageWriter.WriteJson(livelyInfoPath, livelyInfo);
        LivelyPackageWriter.EnsureFallbackThumbnail(stagingDir, livelyInfoPath, decodedPngCandidates);

        var (zipPath, installDir) = LivelyPackageWriter.FinalizeOutput(stagingDir, project.Title, options, notes);

        return new ConversionResult
        {
            Success = true,
            Title = project.Title,
            SourceType = WeWallpaperType.Scene,
            LivelyType = 1,
            OutputZipPath = zipPath,
            InstalledDirectory = installDir,
            ExtractedAssetsCount = extractedCount,
            MappedPropertiesCount = propsObj.Count,
            HasAudioTrack = embeddedAudioRel is not null,
            Warnings = warnings.ToArray(),
            Notes = notes.ToArray()
        };
    }

    private static Dictionary<string, byte[]> LoadSceneFiles(
        string sourceDir,
        WeProject project,
        IList<string> notes,
        IList<string> warnings)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        string? pkgFile = Directory.GetFiles(sourceDir, "*.pkg", SearchOption.TopDirectoryOnly).FirstOrDefault();
        if (pkgFile is not null)
        {
            var entries = PkgReader.ReadFile(pkgFile);
            foreach (var e in entries)
            {
                map[e.Path] = e.Data;
            }
            notes.Add($"Unpacked '{Path.GetFileName(pkgFile)}' ({entries.Count} entries).");
        }
        else
        {
            foreach (string f in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(sourceDir, f).Replace('\\', '/');
                map[rel] = File.ReadAllBytes(f);
            }
            if (map.Count == 0) warnings.Add("Scene directory is empty.");
        }
        return map;
    }

    private static JsonObject BuildSceneConfig(
        JsonElement sceneRoot,
        WeProject project,
        Dictionary<string, byte[]> pkgFiles,
        Dictionary<string, string> texMap,
        Dictionary<string, (int W, int H)> texSizes,
        JsonArray fontsList,
        string? audioRel,
        ConversionOptions options,
        IList<string> warnings,
        IList<string> notes)
    {
        double orthoW = 1920, orthoH = 1080;
        double[] clearColor = [0, 0, 0];

        if (sceneRoot.TryGetProperty("general", out var gen))
        {
            if (gen.TryGetProperty("orthogonalprojection", out var op))
            {
                orthoW = op.TryGetProperty("width", out var wEl) ? wEl.GetDouble() : orthoW;
                orthoH = op.TryGetProperty("height", out var hEl) ? hEl.GetDouble() : orthoH;
            }
            if (gen.TryGetProperty("clearcolor", out var ccEl))
            {
                clearColor = ParseVec3(ccEl.GetString(), [0, 0, 0]);
            }
        }

        var imageLayers = new JsonArray();
        var particles = new JsonArray();
        var texts = new JsonArray();

        if (!sceneRoot.TryGetProperty("objects", out var objectsEl) || objectsEl.ValueKind != JsonValueKind.Array)
            objectsEl = default;

        // First pass: index objects by id for parent transform resolution
        var objById = new Dictionary<int, JsonElement>();
        if (objectsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var obj in objectsEl.EnumerateArray())
            {
                if (obj.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out int id))
                    objById[id] = obj;
            }
        }

        double? firstRingAngle = null;
        string? firstRingUserProp = null;

        if (objectsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var obj in objectsEl.EnumerateArray())
            {
                var (visDefault, visProp) = ParseVisibility(obj);
                if (!visDefault && string.IsNullOrEmpty(visProp))
                    continue; // Hardcoded hidden layer

                string name = GetString(obj, "name");
                var (worldOrigin, worldScale, worldAngle) = ResolveTransform(obj, objById);

                // Particle layer
                if (obj.TryGetProperty("particle", out var partEl) && partEl.ValueKind == JsonValueKind.String)
                {
                    var pNode = BuildParticleConfig(obj, partEl.GetString()!, worldOrigin, worldScale, worldAngle, visProp, visDefault, pkgFiles, texMap, texSizes, warnings);
                    if (pNode is not null) particles.Add(pNode);
                    continue;
                }

                // Text layer
                if (obj.TryGetProperty("text", out var textEl))
                {
                    var tNode = BuildTextConfig(obj, textEl, worldOrigin, worldScale, orthoH, visProp, visDefault, fontsList);
                    if (tNode is not null) texts.Add(tNode);
                    continue;
                }

                // Image / Solid / Compose layer
                if (obj.TryGetProperty("image", out var imgEl) && imgEl.ValueKind == JsonValueKind.String)
                {
                    string modelPath = imgEl.GetString()!;
                    var layerNode = BuildImageLayerConfig(
                        obj,
                        name,
                        modelPath,
                        worldOrigin,
                        worldScale,
                        worldAngle,
                        visProp,
                        visDefault,
                        pkgFiles,
                        texMap,
                        ref firstRingAngle,
                        ref firstRingUserProp,
                        warnings);
                    if (layerNode is not null) imageLayers.Add(layerNode);
                }
            }
        }

        // Sync ring property binding across front/back ring halves if WE only tagged one half
        if (!string.IsNullOrEmpty(firstRingUserProp))
        {
            foreach (var node in imageLayers)
            {
                if (node is JsonObject jo && jo["kind"]?.GetValue<string>() == "audioRing" && jo["visibleProp"] is null)
                {
                    jo["visibleProp"] = firstRingUserProp;
                }
            }
        }

        var userPropDefaults = new JsonObject();
        foreach (var p in project.Properties.Values)
        {
            if (p.Type.Equals("bool", StringComparison.OrdinalIgnoreCase) && p.RawValue is { } rv)
            {
                userPropDefaults[p.Key] = rv.ValueKind == JsonValueKind.True;
            }
        }

        notes.Add($"Parsed scene ({orthoW}x{orthoH}): {imageLayers.Count} visual layer(s), {particles.Count} particle system(s), {texts.Count} text layer(s).");

        return new JsonObject
        {
            ["title"] = project.Title,
            ["orthoWidth"] = orthoW,
            ["orthoHeight"] = orthoH,
            ["clearColor"] = new JsonArray(clearColor[0], clearColor[1], clearColor[2]),
            ["audioFile"] = audioRel,
            ["fonts"] = fontsList,
            ["defaults"] = new JsonObject
            {
                ["playSound"] = options.AutoPlaySound,
                ["soundVolume"] = Math.Clamp(options.DefaultVolumePercent, 0, 100),
                ["audioSensitivity"] = 100,
                ["userProps"] = userPropDefaults
            },
            ["imageLayers"] = imageLayers,
            ["particles"] = particles,
            ["texts"] = texts
        };
    }

    private static JsonObject? BuildImageLayerConfig(
        JsonElement obj,
        string name,
        string modelPath,
        double[] origin,
        double[] scale,
        double angle,
        string? visProp,
        bool visDefault,
        Dictionary<string, byte[]> pkgFiles,
        Dictionary<string, string> texMap,
        ref double? firstRingAngle,
        ref string? firstRingUserProp,
        IList<string> warnings)
    {
        double[] size = ParseVec2(GetString(obj, "size"), [256, 256]);
        double[] color = ParseVec3(GetString(obj, "color"), [1, 1, 1]);
        double alpha = obj.TryGetProperty("alpha", out var alEl) && alEl.TryGetDouble(out double al) ? al : 1.0;

        string? mainTex = null;
        string blending = "translucent";
        bool isVideo = false;

        if (modelPath.Equals("models/util/solidlayer.json", StringComparison.OrdinalIgnoreCase))
        {
            // Check if this solid layer is actually an effect layer (like audio ring)
            if (!obj.TryGetProperty("effects", out _))
            {
                return new JsonObject
                {
                    ["name"] = name,
                    ["kind"] = "solid",
                    ["origin"] = new JsonArray(origin[0], origin[1]),
                    ["size"] = new JsonArray(size[0], size[1]),
                    ["scale"] = new JsonArray(scale[0], scale[1]),
                    ["color"] = new JsonArray(color[0], color[1], color[2])
                };
            }
        }
        else if (!modelPath.Equals("models/util/composelayer.json", StringComparison.OrdinalIgnoreCase))
        {
            (mainTex, blending) = ResolveModelTexture(modelPath, pkgFiles, texMap);
            if (mainTex is not null && mainTex.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                isVideo = true;
        }

        string kind = isVideo ? "video" : "image";
        var fxObj = new JsonObject();

        bool hasRingVideoFx = false;
        bool hasSpinFx = false;
        double ringR = 0.3, ringSoundStrength = 0.135, spinSpeed = 0.2;
        string? opacityMask = null;

        if (obj.TryGetProperty("effects", out var fxArr) && fxArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var fx in fxArr.EnumerateArray())
            {
                var (fxVisDef, fxVisProp) = ParseVisibility(fx);
                if (fxVisProp is not null && string.IsNullOrEmpty(visProp))
                {
                    visProp = fxVisProp;
                    visDefault = fxVisDef;
                }
                else if (!fxVisDef && fxVisProp is null)
                {
                    continue;
                }

                string fxFile = GetString(fx, "file").ToLowerInvariant();
                if (fxFile.Contains("foliagesway"))
                {
                    var pass = GetFirstPass(fx);
                    fxObj["foliageSway"] = new JsonObject
                    {
                        ["mask"] = ResolvePassTexture(pass, 1, texMap),
                        ["strength"] = GetPassFloat(pass, "strength", 0.19),
                        ["speed"] = GetPassFloat(pass, "speeduv", 5.0)
                    };
                }
                else if (fxFile.Contains("pulse"))
                {
                    var pass = GetFirstPass(fx);
                    fxObj["pulse"] = new JsonObject
                    {
                        ["mask"] = ResolvePassTexture(pass, 2, texMap) ?? ResolvePassTexture(pass, 1, texMap),
                        ["amount"] = GetPassFloat(pass, "amount", 0.72),
                        ["audioAmount"] = GetPassFloat(pass, "audioamount", 0.14),
                        ["speed"] = GetPassFloat(pass, "speed", 3.0)
                    };
                }
                else if (fxFile.Contains("iris"))
                {
                    var pass = GetFirstPass(fx);
                    fxObj["iris"] = new JsonObject
                    {
                        ["mask"] = ResolvePassTexture(pass, 1, texMap),
                        ["speed"] = GetPassFloat(pass, "speed", 0.51),
                        ["rough"] = GetPassFloat(pass, "rough", 0.37),
                        ["noiseAmount"] = GetPassFloat(pass, "noiseamount", 0.29)
                    };
                }
                else if (fxFile.Contains("shake"))
                {
                    var pass = GetFirstPass(fx);
                    fxObj["shake"] = new JsonObject
                    {
                        ["mask"] = ResolvePassTexture(pass, 1, texMap) ?? ResolvePassTexture(pass, 3, texMap),
                        ["speed"] = GetPassFloat(pass, "speed", 0.5),
                        ["strength"] = GetPassFloat(pass, "strength", 0.1)
                    };
                }
                else if (fxFile.Contains("bloom"))
                {
                    var pass = GetFirstPass(fx);
                    fxObj["bloom"] = new JsonObject
                    {
                        ["threshold"] = GetPassFloat(pass, "threshold", 0.1),
                        ["opacity"] = GetPassFloat(pass, "opacity", 0.15)
                    };
                }
                else if (fxFile.Contains("simple_audio_bars"))
                {
                    kind = "audioBars";
                    var pass = GetFirstPass(fx);
                    double[] barCol = ParseVec3(GetPassString(pass, "Bar Color"), [0.255, 0.965, 0.953]);
                    fxObj["bars"] = new JsonObject
                    {
                        ["barCount"] = (int)GetPassFloat(pass, "Bar Count", 148),
                        ["barSpacing"] = GetPassFloat(pass, "Bar Spacing", 0.69),
                        ["barColor"] = new JsonArray(barCol[0], barCol[1], barCol[2])
                    };
                }
                else if (fxFile.Contains("/video/effect.json"))
                {
                    hasRingVideoFx = true;
                    var pass = GetFirstPass(fx);
                    ringR = GetPassFloat(pass, "R", 0.3);
                    ringSoundStrength = Math.Max(0.1, GetPassFloat(pass, "Sound Strength", 0.135));
                }
                else if (fxFile.Contains("/spin/effect.json"))
                {
                    hasSpinFx = true;
                    var pass = GetFirstPass(fx);
                    spinSpeed = GetPassFloat(pass, "speed", 0.2);
                }
                else if (fxFile.Contains("/opacity/effect.json"))
                {
                    var pass = GetFirstPass(fx);
                    opacityMask = ResolvePassTexture(pass, 1, texMap);
                }
                else if (!string.IsNullOrWhiteSpace(fxFile) && !fxFile.Contains("blur"))
                {
                    warnings.Add($"Layer '{name}': effect '{fxFile}' uses a custom shader not natively emulated; skipped effect.");
                }
            }
        }

        if (hasRingVideoFx || hasSpinFx)
        {
            kind = "audioRing";
            double maskFlip = 0;
            double drawAngle = angle;
            if (firstRingAngle is null)
            {
                firstRingAngle = angle;
                if (!string.IsNullOrEmpty(visProp)) firstRingUserProp = visProp;
            }
            else if (Math.Abs(Math.Abs(angle - firstRingAngle.Value) - Math.PI) < 0.25)
            {
                // Opposite 180 deg ring layer: keep identical orientation and flip opacity mask cleanly
                drawAngle = firstRingAngle.Value;
                maskFlip = 1.0;
                if (!string.IsNullOrEmpty(visProp)) firstRingUserProp = visProp;
            }
            angle = drawAngle;
            fxObj["ring"] = new JsonObject
            {
                ["r"] = ringR,
                ["soundStrength"] = ringSoundStrength * 1.35,
                ["spinSpeed"] = spinSpeed,
                ["opacityMask"] = opacityMask,
                ["maskFlip"] = maskFlip
            };
        }

        if (kind == "image" && mainTex is null)
            return null;

        return new JsonObject
        {
            ["name"] = name,
            ["kind"] = kind,
            ["texture"] = mainTex,
            ["origin"] = new JsonArray(origin[0], origin[1]),
            ["size"] = new JsonArray(size[0], size[1]),
            ["scale"] = new JsonArray(scale[0], scale[1]),
            ["angle"] = angle,
            ["color"] = new JsonArray(color[0], color[1], color[2]),
            ["alpha"] = alpha,
            ["blending"] = blending,
            ["visibleProp"] = visProp,
            ["visibleDefault"] = visDefault,
            ["effects"] = fxObj
        };
    }

    private static JsonObject? BuildParticleConfig(
        JsonElement obj,
        string particlePath,
        double[] origin,
        double[] scale,
        double angle,
        string? visProp,
        bool visDefault,
        Dictionary<string, byte[]> pkgFiles,
        Dictionary<string, string> texMap,
        Dictionary<string, (int W, int H)> texSizes,
        IList<string> warnings)
    {
        string name = GetString(obj, "name");
        double[] color = [0.35, 0.95, 0.95];
        double alpha = 0.5;
        if (obj.TryGetProperty("instanceoverride", out var ov))
        {
            if (ov.TryGetProperty("colorn", out var cn)) color = ParseVec3(cn.GetString(), color);
            if (ov.TryGetProperty("alpha", out var al) && al.TryGetDouble(out double a)) alpha = a;
        }

        string preset = "stars";
        string? texRel = null;
        int cols = 1, rows = 1, count = 1, cellW = 128, cellH = 128;

        if (pkgFiles.TryGetValue(particlePath, out byte[]? pBytes))
        {
            using var pDoc = JsonDocument.Parse(pBytes, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var pRoot = pDoc.RootElement;

            string matPath = GetString(pRoot, "material");
            if (!string.IsNullOrEmpty(matPath))
            {
                (texRel, _) = ResolveMaterialTexture(matPath, pkgFiles, texMap);
            }

            bool isRope = pRoot.TryGetProperty("renderer", out var rendEl) &&
                          rendEl.ValueKind == JsonValueKind.Array &&
                          rendEl.EnumerateArray().Any(r => GetString(r, "name").Equals("rope", StringComparison.OrdinalIgnoreCase));

            if (isRope || name.Contains("string", StringComparison.OrdinalIgnoreCase))
            {
                preset = "strings";
            }
            else if (name.Contains("flare", StringComparison.OrdinalIgnoreCase) || particlePath.Contains("Flare", StringComparison.OrdinalIgnoreCase))
            {
                preset = "flare";
            }
            else if (texRel is not null && TryParseSpriteSheetName(Path.GetFileNameWithoutExtension(texRel), out cellW, out cellH, out count))
            {
                preset = "notes";
                if (texSizes.TryGetValue(texRel, out var sz) && cellW > 0 && cellH > 0)
                {
                    cols = Math.Max(1, sz.W / cellW);
                    rows = Math.Max(1, sz.H / cellH);
                }
            }
            else if (name.Contains("note", StringComparison.OrdinalIgnoreCase))
            {
                preset = "notes";
            }
            else
            {
                preset = "stars";
            }
        }
        else
        {
            warnings.Add($"Particle definition '{particlePath}' was missing from package; using ambient stars fallback.");
        }

        return new JsonObject
        {
            ["name"] = name,
            ["preset"] = preset,
            ["origin"] = new JsonArray(origin[0], origin[1]),
            ["scale"] = new JsonArray(scale[0], scale[1]),
            ["angle"] = angle,
            ["color"] = new JsonArray(color[0], color[1], color[2]),
            ["alpha"] = alpha,
            ["texture"] = texRel,
            ["sheetCols"] = cols,
            ["sheetRows"] = rows,
            ["sheetCount"] = count,
            ["cellSize"] = new JsonArray(cellW, cellH),
            ["visibleProp"] = visProp,
            ["visibleDefault"] = visDefault
        };
    }

    private static JsonObject? BuildTextConfig(
        JsonElement obj,
        JsonElement textEl,
        double[] origin,
        double[] scale,
        double orthoH,
        string? visProp,
        bool visDefault,
        JsonArray fontsList)
    {
        string name = GetString(obj, "name");
        double[] color = ParseVec3(GetString(obj, "color"), [1, 1, 1]);
        double pointSize = obj.TryGetProperty("pointsize", out var psEl) && psEl.TryGetDouble(out double ps) ? ps : 32.0;

        string fontPath = GetString(obj, "font");
        string fontFamily = Path.GetFileNameWithoutExtension(fontPath);
        if (string.IsNullOrWhiteSpace(fontFamily) && fontsList.Count > 0)
            fontFamily = fontsList[0]?["family"]?.GetValue<string>() ?? string.Empty;

        string valueStr = string.Empty;
        string scriptStr = string.Empty;
        JsonElement scriptProps = default;

        if (textEl.ValueKind == JsonValueKind.String)
        {
            valueStr = textEl.GetString() ?? string.Empty;
        }
        else if (textEl.ValueKind == JsonValueKind.Object)
        {
            valueStr = GetString(textEl, "value");
            scriptStr = GetString(textEl, "script");
            textEl.TryGetProperty("scriptproperties", out scriptProps);
        }

        string mode = "static";
        bool use24h = false;
        bool showSeconds = false;
        string delimiter = ":";
        string dayFormat = "full";
        string monthFormat = "abbr";
        bool showDay = true;

        if (scriptStr.Contains("getHours", StringComparison.Ordinal) || name.Contains("Clock", StringComparison.OrdinalIgnoreCase))
        {
            mode = "clock";
            if (scriptProps.ValueKind == JsonValueKind.Object)
            {
                if (scriptProps.TryGetProperty("use24hFormat", out var u24) && (u24.ValueKind == JsonValueKind.True || u24.ValueKind == JsonValueKind.False))
                    use24h = u24.GetBoolean();
                if (scriptProps.TryGetProperty("showSeconds", out var ss) && (ss.ValueKind == JsonValueKind.True || ss.ValueKind == JsonValueKind.False))
                    showSeconds = ss.GetBoolean();
                if (scriptProps.TryGetProperty("delimiter", out var dl) && dl.ValueKind == JsonValueKind.String)
                    delimiter = dl.GetString() ?? ":";
            }
        }
        else if (scriptStr.Contains("getDay", StringComparison.Ordinal))
        {
            bool propsShowDay = scriptProps.ValueKind == JsonValueKind.Object &&
                                scriptProps.TryGetProperty("showDay", out var sd) &&
                                sd.ValueKind == JsonValueKind.True;

            if (name.Contains("Day", StringComparison.OrdinalIgnoreCase) || propsShowDay)
            {
                mode = "day";
                showDay = true;
                if (scriptProps.ValueKind == JsonValueKind.Object &&
                    scriptProps.TryGetProperty("dayFormat", out var df) &&
                    df.GetString() == "1")
                {
                    dayFormat = "abbr";
                }
            }
            else
            {
                mode = "date";
                if (scriptProps.ValueKind == JsonValueKind.Object &&
                    scriptProps.TryGetProperty("monthFormat", out var mf))
                {
                    monthFormat = mf.GetString() switch
                    {
                        "1" => "numeric",
                        "3" => "full",
                        _ => "abbr"
                    };
                }
            }
        }

        double estPx = mode switch
        {
            "day" => Math.Clamp(pointSize * Math.Abs(scale[1]) * 2.8, 52, 140),
            "date" => Math.Clamp(pointSize * Math.Abs(scale[1]) * 3.8, 28, 64),
            "clock" => Math.Clamp(pointSize * Math.Abs(scale[1]) * 4.8, 34, 72),
            _ => Math.Clamp(pointSize * Math.Abs(scale[1]) * 2.0, 24, 140)
        };

        return new JsonObject
        {
            ["name"] = name,
            ["mode"] = mode,
            ["text"] = valueStr,
            ["fontFamily"] = fontFamily,
            ["fontSizePx"] = estPx,
            ["origin"] = new JsonArray(origin[0], origin[1]),
            ["color"] = new JsonArray(color[0], color[1], color[2]),
            ["use24h"] = use24h,
            ["showSeconds"] = showSeconds,
            ["delimiter"] = delimiter,
            ["dayFormat"] = dayFormat,
            ["monthFormat"] = monthFormat,
            ["showDay"] = showDay,
            ["visibleProp"] = visProp,
            ["visibleDefault"] = visDefault
        };
    }

    private static (string? TextureRel, string Blending) ResolveModelTexture(
        string modelPath,
        Dictionary<string, byte[]> pkgFiles,
        Dictionary<string, string> texMap)
    {
        if (!pkgFiles.TryGetValue(modelPath, out byte[]? modelBytes))
            return (null, "translucent");

        try
        {
            using var doc = JsonDocument.Parse(modelBytes, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            string matPath = GetString(doc.RootElement, "material");
            if (!string.IsNullOrEmpty(matPath))
                return ResolveMaterialTexture(matPath, pkgFiles, texMap);
        }
        catch { }
        return (null, "translucent");
    }

    private static (string? TextureRel, string Blending) ResolveMaterialTexture(
        string matPath,
        Dictionary<string, byte[]> pkgFiles,
        Dictionary<string, string> texMap)
    {
        if (!pkgFiles.TryGetValue(matPath, out byte[]? matBytes))
            return (null, "translucent");

        try
        {
            using var doc = JsonDocument.Parse(matBytes, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.TryGetProperty("passes", out var passes) && passes.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in passes.EnumerateArray())
                {
                    string blending = GetString(p, "blending");
                    if (string.IsNullOrEmpty(blending)) blending = "translucent";
                    if (p.TryGetProperty("textures", out var texArr) && texArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var t in texArr.EnumerateArray())
                        {
                            if (t.ValueKind == JsonValueKind.String && texMap.TryGetValue(t.GetString()!, out string? rel))
                                return (rel, blending);
                        }
                    }
                }
            }
        }
        catch { }
        return (null, "translucent");
    }

    private static void RegisterTexLookupKeys(
        Dictionary<string, string> texMap,
        Dictionary<string, (int W, int H)> texSizes,
        string pkgPath,
        string relWeb,
        int w,
        int h)
    {
        texSizes[relWeb] = (w, h);
        texMap[pkgPath] = relWeb;
        string noExt = pkgPath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase)
            ? pkgPath[..^4] : pkgPath;
        texMap[noExt] = relWeb;
        if (noExt.StartsWith("materials/", StringComparison.OrdinalIgnoreCase))
            texMap[noExt["materials/".Length..]] = relWeb;
        texMap[Path.GetFileNameWithoutExtension(pkgPath)] = relWeb;
    }

    private static (double[] Origin, double[] Scale, double Angle) ResolveTransform(
        JsonElement obj,
        Dictionary<int, JsonElement> objById)
    {
        double[] origin = ParseVec2(GetString(obj, "origin"), [0, 0]);
        double[] scale = ParseVec2(GetString(obj, "scale"), [1, 1]);
        double[] angles = ParseVec3(GetString(obj, "angles"), [0, 0, 0]);
        double angle = angles[2];

        if (obj.TryGetProperty("parent", out var parEl) && parEl.TryGetInt32(out int parentId) &&
            objById.TryGetValue(parentId, out var parentObj))
        {
            var (pOrigin, pScale, pAngle) = ResolveTransform(parentObj, objById);
            origin = [pOrigin[0] + origin[0] * pScale[0], pOrigin[1] + origin[1] * pScale[1]];
            scale = [pScale[0] * scale[0], pScale[1] * scale[1]];
            angle += pAngle;
        }

        return (origin, scale, angle);
    }

    private static (bool DefaultVisible, string? UserProperty) ParseVisibility(JsonElement el)
    {
        if (!el.TryGetProperty("visible", out var v))
            return (true, null);

        if (v.ValueKind == JsonValueKind.True) return (true, null);
        if (v.ValueKind == JsonValueKind.False) return (false, null);
        if (v.ValueKind == JsonValueKind.Object)
        {
            bool defVal = !v.TryGetProperty("value", out var valEl) || valEl.ValueKind != JsonValueKind.False;
            string? userProp = v.TryGetProperty("user", out var uEl) && uEl.ValueKind == JsonValueKind.String
                ? uEl.GetString() : null;
            return (defVal, userProp);
        }
        return (true, null);
    }

    private static JsonElement GetFirstPass(JsonElement fx)
    {
        if (fx.TryGetProperty("passes", out var pArr) && pArr.ValueKind == JsonValueKind.Array && pArr.GetArrayLength() > 0)
            return pArr[0];
        return default;
    }

    private static double GetPassFloat(JsonElement pass, string key, double fallback)
    {
        if (pass.ValueKind == JsonValueKind.Object &&
            pass.TryGetProperty("constantshadervalues", out var csv) &&
            csv.ValueKind == JsonValueKind.Object &&
            csv.TryGetProperty(key, out var valEl) &&
            valEl.TryGetDouble(out double d))
        {
            return d;
        }
        return fallback;
    }

    private static string GetPassString(JsonElement pass, string key)
    {
        if (pass.ValueKind == JsonValueKind.Object &&
            pass.TryGetProperty("constantshadervalues", out var csv) &&
            csv.ValueKind == JsonValueKind.Object &&
            csv.TryGetProperty(key, out var valEl) &&
            valEl.ValueKind == JsonValueKind.String)
        {
            return valEl.GetString() ?? string.Empty;
        }
        return string.Empty;
    }

    private static string? ResolvePassTexture(JsonElement pass, int index, Dictionary<string, string> texMap)
    {
        if (pass.ValueKind != JsonValueKind.Object ||
            !pass.TryGetProperty("textures", out var tArr) ||
            tArr.ValueKind != JsonValueKind.Array ||
            tArr.GetArrayLength() <= index)
        {
            return null;
        }
        var el = tArr[index];
        if (el.ValueKind == JsonValueKind.String && texMap.TryGetValue(el.GetString()!, out string? rel))
            return rel;
        return null;
    }

    private static bool TryParseSpriteSheetName(string name, out int w, out int h, out int count)
    {
        w = 0; h = 0; count = 0;
        var m = SpriteSheetRegex().Match(name);
        if (!m.Success) return false;
        w = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        h = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        count = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        return w > 0 && h > 0 && count > 0;
    }

    [GeneratedRegex(@"_(\d+)x(\d+)_(\d+)$")]
    private static partial Regex SpriteSheetRegex();

    private static double[] ParseVec2(string? s, double[] fallback)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        string[] parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
        {
            return [x, y];
        }
        return fallback;
    }

    private static double[] ParseVec3(string? s, double[] fallback)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        string[] parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y) &&
            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double z))
        {
            return [x, y, z];
        }
        return fallback;
    }

    private static string GetString(JsonElement el, string prop) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? string.Empty
            : string.Empty;

    private static string SanitizeAssetName(string raw)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            raw = raw.Replace(c, '_');
        return string.IsNullOrWhiteSpace(raw) ? "texture" : raw;
    }

    private static string GetUniqueFilePath(string dir, string fileName)
    {
        string candidate = Path.Combine(dir, fileName);
        if (!File.Exists(candidate)) return candidate;
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        int n = 1;
        do
        {
            candidate = Path.Combine(dir, $"{stem}_{n++}{ext}");
        } while (File.Exists(candidate));
        return candidate;
    }
}
