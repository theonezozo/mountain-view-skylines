using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Xml;
using ColossalFramework;
using ColossalFramework.IO;
using ColossalFramework.Packaging;
using ColossalFramework.UI;
using ICities;
using UnityEngine;

namespace MountainView
{
    public sealed class Mod : IUserMod
    {
        public string Name { get { return "Mountain View Recreation"; } }
        public string Description
        {
            get { return "One-shot, local Mountain View city generator. Never imports into an existing city."; }
        }

        public void OnEnabled()
        {
            if (!File.Exists(Path.Combine(Bootstrap.Root, "request.txt"))) return;
            GameObject host = new GameObject("MountainViewGenerator");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Bootstrap>();
        }
    }

    public sealed class Loading : LoadingExtensionBase
    {
        public override void OnLevelLoaded(LoadMode mode)
        {
            if (Bootstrap.Current != null) Bootstrap.Current.Loaded(mode);
        }
    }

    public sealed class Bootstrap : MonoBehaviour
    {
        public static readonly string Root = Path.Combine(DataLocation.localApplicationData, "Addons/Mods/MountainViewRecreation");
        public static Bootstrap Current;
        public static string RunIdentifier;
        public static int SimulationErrors;
        private const int RetainedRunLogs = 20;
        private string mode;
        private bool started;
        private bool initializedFromSeed;
        private bool simulationCompleted;
        private int frames;
        private uint soakFrames = DefaultSoakFrames;
        private const uint DefaultSoakFrames = 98304;
        private const uint CrimeSampleFrames = 4096;
        private const uint AirportSoakFrames = 16384;
        private const uint AirportSampleFrames = 64;
        private const uint AirportRecordFrames = 1024;
        private const uint MetroSoakFrames = 16384;
        private const uint MetroSampleFrames = 64;
        private const uint MetroRecordFrames = 1024;

        private struct CloseUp
        {
            public readonly string Name;
            public readonly float X, Z, Distance, Heading, Pitch, Height;
            public readonly bool Underground;

            public CloseUp(string name, float x, float z, float distance, float heading, float pitch,
                bool underground = false, float height = 70f)
            {
                Name = name;
                X = x;
                Z = z;
                Distance = distance;
                Heading = heading;
                Pitch = pitch;
                Underground = underground;
                Height = height;
            }
        }

        // Every verification run photographs the largest interchanges, the downtown station,
        // the Rengstorff level crossing, Shoreline's overpass above Central Expressway, the Moffett airfield, the
        // bus depot at VTA's North Division yard, two entrances of the VTA metro and, in the underground view that
        // shows tunnels and the trains in them, the whole metro line and one of its trains, so the overpass
        // geometry, the rail hub, the crossings, the airport, the depot and the metro can be checked
        // by eye as well as by the audits.
        private static readonly CloseUp[] CloseUps =
        {
            new CloseUp("interchange-ca85-southbay", 944f, -1651f, 650f, 30f, 40f),
            new CloseUp("interchange-southbay-bayshore", 3836f, 184f, 650f, 30f, 40f),
            new CloseUp("interchange-bayshore-moffett", 783f, 1071f, 650f, 30f, 40f),
            new CloseUp("overpass-southbay-central", 1903f, -1263f, 600f, 30f, 40f),
            new CloseUp("downtown-station", 274f, -518f, 450f, 0f, 50f),
            new CloseUp("rengstorff-crossing", -1637f, 447f, 260f, 20f, 45f),
            new CloseUp("shoreline-over-central", -271f, -215f, 450f, 30f, 35f),
            new CloseUp("moffett-airfield", 2740f, 2060f, 600f, 30f, 40f),
            new CloseUp("vta-bus-depot", 332f, 1517f, 250f, 0f, 50f),
            new CloseUp("vta-metro-downtown", 130f, -492f, 160f, 0f, 50f),
            new CloseUp("vta-metro-moffett-park", 3974f, 378f, 160f, 0f, 50f),
            new CloseUp("vta-metro-underground", 2370f, 223f, 4800f, 0f, 90f, true)
        };

        public static void Log(string message)
        {
            string line = DateTime.UtcNow.ToString("o") + " " + message;
            File.AppendAllText(Path.Combine(Root, "run.log"), line + "\n");
            Debug.Log("[MountainView] " + message);
        }

        // The macOS player cannot run the game's DX11 depth-of-field shader, yet CameraController re-enables the
        // effect every frame from the saved camera preferences. Each attempt writes two Unity warnings, which
        // grew a single game log past a gigabyte. Dropping only that unsupported component stops the loop; the
        // controller null-checks it and the player's saved settings are left untouched.
        private void Update()
        {
            if (++frames % 10 == 0) RemoveDepthOfField();
        }

        private static void RemoveDepthOfField()
        {
            foreach (CameraController controller in UnityEngine.Object.FindObjectsOfType<CameraController>())
                foreach (Behaviour effect in controller.GetComponents<Behaviour>())
                    if (effect != null && effect.GetType().FullName == "UnityStandardAssets.ImageEffects.DepthOfField")
                    {
                        Log("Removed the unsupported depth-of-field image effect to keep the game log small");
                        UnityEngine.Object.Destroy(effect);
                    }
        }

        // run.log is appended to by every run; compress the previous run's log so it never grows without bound.
        private static void ArchivePreviousRunLog()
        {
            try
            {
                string current = Path.Combine(Root, "run.log");
                if (!File.Exists(current)) return;
                string folder = Path.Combine(Root, "logs");
                Directory.CreateDirectory(folder);
                string archive = Path.Combine(folder, "run-" +
                    File.GetLastWriteTimeUtc(current).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log.gz");
                string partial = archive + ".tmp";
                byte[] buffer = new byte[65536];
                using (FileStream input = File.OpenRead(current))
                using (GZipStream output = new GZipStream(File.Create(partial), CompressionMode.Compress))
                {
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, count);
                }
                if (File.Exists(archive)) File.Delete(archive);
                File.Move(partial, archive);
                File.Delete(current);
                string[] archives = Directory.GetFiles(folder, "run-*.log.gz");
                Array.Sort(archives, StringComparer.Ordinal);
                for (int i = 0; i < archives.Length - RetainedRunLogs; i++) File.Delete(archives[i]);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[MountainView] Could not archive the previous run.log: " + exception.Message);
            }
        }

        private IEnumerator Start()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 30;
            Application.logMessageReceivedThreaded += ObserveLog;
            Current = this;
            mode = File.ReadAllText(Path.Combine(Root, "request.txt")).Trim();
            // "crime", "airport" and "metro" optionally carry the soak length in simulation frames, e.g. "crime:65536".
            if (mode == "airport") soakFrames = AirportSoakFrames;
            if (mode == "metro") soakFrames = MetroSoakFrames;
            int separator = mode.IndexOf(':');
            if (separator > 0 && (mode.StartsWith("crime:", StringComparison.Ordinal) ||
                mode.StartsWith("airport:", StringComparison.Ordinal) ||
                mode.StartsWith("metro:", StringComparison.Ordinal)))
            {
                uint requested;
                if (!uint.TryParse(mode.Substring(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out requested) ||
                    requested < CrimeSampleFrames)
                {
                    Log("ERROR: Unknown request: " + mode);
                    yield break;
                }
                soakFrames = requested;
                mode = mode.Substring(0, separator);
            }
            if (mode != "probe" && mode != "build" && mode != "verify" && mode != "repair" && mode != "terrain" &&
                mode != "audit" && mode != "lots" && mode != "integrate" && mode != "settle" && mode != "diagnose" &&
                mode != "crime" && mode != "airport" && mode != "metro")
            {
                Log("ERROR: Unknown request: " + mode);
                yield break;
            }
            File.Move(Path.Combine(Root, "request.txt"),
                Path.Combine(Root, "request-" + DateTime.UtcNow.Ticks + ".consumed"));
            ArchivePreviousRunLog();
            Log("Starting " + mode);
            yield return new WaitForSeconds(8f);
            while (!Singleton<LoadingManager>.exists ||
                   Singleton<LoadingManager>.instance.m_currentlyLoading ||
                   UIView.library == null || !UnityEngine.SceneManagement.SceneManager.GetSceneByName("MainMenu").isLoaded)
                yield return null;
            try
            {
                string initialization = Path.Combine(Root, "initialization-save.txt");
                if (mode == "build" && File.Exists(initialization))
                {
                    string[] seed = File.ReadAllLines(initialization);
                    if (seed.Length != 2 || !seed[0].StartsWith("Mountain View Initialization ", StringComparison.Ordinal))
                        throw new InvalidDataException("The recorded empty-city initialization is invalid");
                    RunIdentifier = new Guid(seed[1]).ToString();
                    initializedFromSeed = true;
                    LoadSavedCity(seed[0]);
                }
                else if (mode == "verify" || mode == "repair" || mode == "terrain" || mode == "audit" ||
                    mode == "lots" || mode == "integrate" || mode == "settle" || mode == "diagnose" || mode == "crime" ||
                    mode == "airport" || mode == "metro")
                {
                    string saveName = File.ReadAllText(Path.Combine(Root,
                        mode == "integrate" || mode == "settle" || mode == "diagnose" ? "integration-save-name.txt" : "save-name.txt")).Trim();
                    if ((mode == "integrate" || mode == "settle" || mode == "diagnose") &&
                        !saveName.StartsWith("Mountain View Integration ", StringComparison.Ordinal))
                        throw new InvalidDataException("The recorded integration checkpoint is invalid");
                    LoadSavedCity(saveName);
                }
                else
                {
                    RunIdentifier = Guid.NewGuid().ToString();
                    SimulationMetaData metadata = new SimulationMetaData();
                    metadata.m_CityName = "Mountain View, California";
                    metadata.m_MapName = "Mountain View";
                    metadata.m_environment = "Sunny";
                    metadata.m_gameInstanceIdentifier = RunIdentifier;
                    metadata.m_invertTraffic = SimulationMetaData.MetaBool.False;
                    metadata.m_disableAchievements = SimulationMetaData.MetaBool.True;
                    metadata.m_startingDateTime = new DateTime(2026, 1, 1);
                    metadata.m_currentDateTime = metadata.m_startingDateTime;
                    metadata.m_updateMode = SimulationManager.UpdateMode.NewGameFromMap;
                    Log("Loading a new, isolated, empty temperate city");
                    Singleton<LoadingManager>.instance.LoadLevel((Package.Asset)null, "Game", "InGame", metadata);
                }
            }
            catch (Exception exception)
            {
                started = true;
                Fail(exception);
            }
        }

        private static void ObserveLog(string condition, string stackTrace, LogType type)
        {
            if (condition.StartsWith("Simulation error:", StringComparison.Ordinal))
                System.Threading.Interlocked.Increment(ref SimulationErrors);
        }

        private void OnDestroy()
        {
            Application.logMessageReceivedThreaded -= ObserveLog;
        }

        private static void LoadSavedCity(string saveName)
        {
            Package.Asset save = PackageManager.FindAssetByName(saveName + "." + saveName, UserAssetType.SaveGameMetaData);
            if (save == null) throw new InvalidOperationException("Saved city metadata not found: " + saveName);
            SaveGameMetaData metadata = save.Instantiate<SaveGameMetaData>();
            if (metadata.assetRef == null)
                throw new InvalidDataException("Saved city has no simulation data: " + saveName);
            Log("Loading saved city: " + metadata.cityName);
            SimulationMetaData reload = new SimulationMetaData();
            reload.m_updateMode = SimulationManager.UpdateMode.LoadGame;
            reload.m_CityName = metadata.cityName;
            Singleton<LoadingManager>.instance.LoadLevel(metadata.assetRef, "Game", "InGame", reload);
        }

        public void Loaded(LoadMode loadMode)
        {
            if (started) return;
            started = true;
            Log("Level loaded: " + loadMode);
            StartCoroutine(AfterLoad(loadMode));
        }

        private IEnumerator AfterLoad(LoadMode loadMode)
        {
            yield return new WaitForSeconds(3f);
            try
            {
                if ((mode == "probe" || mode == "build") &&
                    (loadMode != (initializedFromSeed ? LoadMode.LoadGame : LoadMode.NewGame) || RunIdentifier == null ||
                     Singleton<SimulationManager>.instance.m_metaData.m_gameInstanceIdentifier != RunIdentifier))
                    throw new InvalidOperationException("Refusing to act on a city not created by this request");
                if ((mode == "repair" || mode == "verify" || mode == "terrain" || mode == "audit" ||
                    mode == "lots" || mode == "integrate" || mode == "settle" || mode == "diagnose" || mode == "crime" ||
                    mode == "airport" || mode == "metro") &&
                    loadMode != LoadMode.LoadGame)
                    throw new InvalidOperationException("The recorded city did not load in native saved-game mode");
                Singleton<LoadingManager>.instance.autoSaveTimer.Stop();
                Screen.SetResolution(1200, 800, false);
                DumpPrefabs();
                Singleton<SimulationManager>.instance.SimulationPaused = true;
                if (mode == "probe")
                {
                    Log("PROBE COMPLETE");
                    Application.Quit();
                }
                else if (mode == "build")
                {
                    // Native deserialization initializes citizen/vehicle groups and other simulation caches.
                    if (!initializedFromSeed) StartCoroutine(SaveCity(true));
                    else StartCoroutine(BuildAndSave());
                }
                else if (mode == "crime")
                {
                    StartCoroutine(CrimeSoak());
                }
                else if (mode == "airport")
                {
                    StartCoroutine(AirportTest());
                }
                else if (mode == "metro")
                {
                    StartCoroutine(MetroTest());
                }
                else
                {
                    StartCoroutine(FinishVerification());
                }
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        private IEnumerator FinishVerification()
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            EconomyManager economy = Singleton<EconomyManager>.instance;
            Log("Reload defaults: district0=" + Singleton<DistrictManager>.instance.m_districts.m_buffer[0].m_flags +
                ", electricityBudget=" + economy.GetBudget(ItemClass.Service.Electricity, ItemClass.SubService.None, false) +
                ", waterBudget=" + economy.GetBudget(ItemClass.Service.Water, ItemClass.SubService.None, false));
            if (mode == "repair" || mode == "terrain" || mode == "audit" || mode == "lots" ||
                mode == "integrate" || mode == "settle" || mode == "diagnose")
            {
                Exception failure = null;
                bool complete = false;
                uint repairTick = uint.MaxValue;
                simulation.AddAction(delegate
                {
                    repairTick = simulation.m_currentTickIndex;
                    try
                    {
                        if (mode == "audit") CityBuilder.AuditLots();
                        else if (mode == "diagnose") CityBuilder.DiagnoseIntegration();
                        else if (mode == "integrate" || mode == "settle") CityBuilder.RepairIntegration();
                        else if (mode == "lots") { CityBuilder.RepairTerrain(); CityBuilder.RepairLots(); }
                        else if (mode == "terrain") CityBuilder.RepairTerrain();
                        else
                        {
                            CityBuilder.AlignMunicipalServices();
                            CityBuilder.NormalizeUtilityElevation();
                            CityBuilder.ExpandUtilityCapacity();
                            CityBuilder.ConnectWaterFacilities();
                            CityBuilder.ConnectPowerSupply();
                            CityBuilder.FinalizeImportedConstruction();
                        }
                    }
                    catch (Exception exception) { failure = exception; }
                    finally { complete = true; }
                });
                while (!complete || ((mode == "integrate" || mode == "settle") && simulation.m_currentTickIndex <= repairTick + 1))
                    yield return null;
                if (failure != null)
                {
                    Fail(failure);
                    if (mode == "diagnose") Application.Quit();
                    yield break;
                }
                if (mode == "audit" || mode == "diagnose") { Application.Quit(); yield break; }
            }
            if (mode == "integrate" || mode == "settle")
            {
                bool pathsReady = false;
                Exception pathFailure = null;
                simulation.AddAction(delegate
                {
                    try
                    {
                        CityBuilder.RepairLots();
                        CityBuilder.SettleTransitPaths(true);
                        CityBuilder.DiagnoseIntegration();
                    }
                    catch (Exception exception) { pathFailure = exception; }
                    finally { pathsReady = true; }
                });
                while (!pathsReady) yield return null;
                if (pathFailure != null) { Fail(pathFailure); yield break; }
            }
            int initialResidential = CityBuilder.ResidentialCount();
            uint startFrame = simulation.m_currentFrameIndex;
            simulation.m_dayTimeOffsetFrames = ((SimulationManager.DAYTIME_FRAMES >> 1) -
                startFrame) & (SimulationManager.DAYTIME_FRAMES - 1);
            UIView.library.Hide("UnlockingPanel");
            simulation.ForcedSimulationPaused = false;
            simulation.SelectedSimulationSpeed = 3;
            simulation.SimulationPaused = false;
            float deadline = Time.realtimeSinceStartup + 1800f;
            float nextReport = 0;
            uint requiredFrames = mode == "settle" ? 4096u : 16384u;
            while (simulation.m_currentFrameIndex - startFrame < requiredFrames && Time.realtimeSinceStartup < deadline)
            {
                DismissMilestonePause(simulation);
                if (Time.realtimeSinceStartup >= nextReport)
                {
                    LogSimulationState();
                    nextReport = Time.realtimeSinceStartup + 30f;
                }
                yield return null;
            }
            simulation.SimulationPaused = true;
            Log("Reload simulation frames: " + (simulation.m_currentFrameIndex - startFrame));
            if (simulation.m_currentFrameIndex - startFrame < requiredFrames)
            {
                Fail(new InvalidOperationException("Reloaded city did not advance enough simulation frames"));
                yield break;
            }
            if (mode == "integrate" || mode == "settle")
            {
                Exception powerFailure = null;
                bool powerRepairComplete = false;
                simulation.AddAction(delegate
                {
                    try { CityBuilder.FinalizeGrowth(); }
                    catch (Exception exception) { powerFailure = exception; }
                    finally { powerRepairComplete = true; }
                });
                while (!powerRepairComplete) yield return null;
                if (powerFailure != null) { Fail(powerFailure); yield break; }
                yield return StartCoroutine(AdvanceSimulation(512, 180f, "Final service settling"));
                if (!simulationCompleted) yield break;
            }
            yield return StartCoroutine(SettlePowerGrid(mode == "integrate" || mode == "settle"));
            if (!simulationCompleted) yield break;
            Exception verificationFailure = null;
            bool verificationComplete = false;
            simulation.AddAction(delegate
            {
                try
                {
                    if (mode == "integrate" || mode == "settle") CityBuilder.FinalizeZoning();
                    CityBuilder.AuditLots();
                    CityBuilder.Verify();
                    int remaining = CityBuilder.ResidentialCount();
                    Log("Residential retention: " + initialResidential + " -> " + remaining);
                    if (remaining < initialResidential * 99 / 100)
                        throw new InvalidOperationException("More than one percent of homes disappeared during the simulation check");
                }
                catch (Exception exception) { verificationFailure = exception; }
                finally { verificationComplete = true; }
            });
            while (!verificationComplete) yield return null;
            CameraController camera = UnityEngine.Object.FindObjectOfType<CameraController>();
            if (camera != null)
            {
                camera.m_maxDistance = 10000;
                camera.m_freeCamera = true;
                camera.m_targetPosition = new Vector3(0, 70, 0);
                camera.m_targetSize = 9000;
                camera.m_targetAngle = new Vector2(0, 65);
                camera.SetOverrideModeOn(camera.m_targetPosition, camera.m_targetAngle, camera.m_targetSize);
            }
            yield return new WaitForSeconds(3f);
            Application.CaptureScreenshot(Path.Combine(Root, "overview.png"));
            yield return new WaitForSeconds(3f);
            if (camera != null)
            {
                camera.m_targetPosition = new Vector3(-300, 70, -900);
                camera.m_targetSize = 2200;
                camera.m_targetAngle = new Vector2(0, 55);
                camera.SetOverrideModeOn(camera.m_targetPosition, camera.m_targetAngle, camera.m_targetSize);
            }
            yield return new WaitForSeconds(3f);
            Application.CaptureScreenshot(Path.Combine(Root, "downtown.png"));
            yield return new WaitForSeconds(3f);
            if (camera != null)
            {
                camera.m_targetPosition = new Vector3(-500, 70, 2600);
                camera.m_targetSize = 2600;
                camera.SetOverrideModeOn(camera.m_targetPosition, camera.m_targetAngle, camera.m_targetSize);
                yield return new WaitForSeconds(3f);
                Application.CaptureScreenshot(Path.Combine(Root, "shoreline.png"));
                yield return new WaitForSeconds(3f);
                foreach (CloseUp view in CloseUps)
                    yield return StartCoroutine(Photograph(camera, view, view.Name));
                yield return StartCoroutine(PhotographTrain(camera, "vta-metro-train"));
                camera.m_targetPosition = new Vector3(-300, 70, -900);
                camera.m_targetSize = 2200;
                camera.m_freeCamera = false;
                camera.SetOverrideModeOff();
            }
            if (verificationFailure != null)
            {
                Fail(verificationFailure);
                if (mode == "integrate" || mode == "settle") yield return StartCoroutine(SaveCity(false, true));
                yield break;
            }
            if (mode == "repair" || mode == "terrain" || mode == "lots" || mode == "integrate" || mode == "settle")
            {
                yield return StartCoroutine(SaveCity());
                yield break;
            }
            File.Delete(Path.Combine(Root, "error.txt"));
            Log("RELOAD VERIFIED");
            Application.Quit();
        }

        // Read-only: runs the saved city (plus any what-if changes in crime-experiment.tsv) for a long stretch,
        // samples crime and police activity as it goes, writes per-building and per-station detail, and quits
        // without saving, so a measurement can never alter a delivered city.
        private IEnumerator CrimeSoak()
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            Exception failure = null;
            bool ready = false;
            simulation.AddAction(delegate
            {
                try
                {
                    CityBuilder.ApplyCrimeExperiment();
                    CityBuilder.WriteCrimeAudit("crime-start");
                }
                catch (Exception exception) { failure = exception; }
                finally { ready = true; }
            });
            while (!ready) yield return null;
            if (failure != null) { Fail(failure); Application.Quit(); yield break; }

            uint startFrame = simulation.m_currentFrameIndex;
            simulation.m_dayTimeOffsetFrames = ((SimulationManager.DAYTIME_FRAMES >> 1) -
                startFrame) & (SimulationManager.DAYTIME_FRAMES - 1);
            string timeline = Path.Combine(Root, "crime-timeline.tsv");
            File.WriteAllText(timeline, CityBuilder.CrimeTimelineHeader() + "\n");
            UIView.library.Hide("UnlockingPanel");
            simulation.ForcedSimulationPaused = false;
            simulation.SelectedSimulationSpeed = 3;
            simulation.SimulationPaused = false;
            Log("Crime soak: " + soakFrames + " frames from frame " + startFrame);
            float deadline = Time.realtimeSinceStartup + 3600f;
            float nextReport = 0;
            uint nextSample = 0;
            uint elapsed = 0;
            while (elapsed < soakFrames && Time.realtimeSinceStartup < deadline)
            {
                DismissMilestonePause(simulation);
                elapsed = simulation.m_currentFrameIndex - startFrame;
                if (elapsed >= nextSample)
                {
                    nextSample += CrimeSampleFrames;
                    uint sampled = elapsed;
                    string row = null;
                    simulation.AddAction(delegate
                    {
                        try { row = CityBuilder.SampleCrime(sampled); }
                        catch (Exception exception) { failure = exception; row = string.Empty; }
                    });
                    while (row == null) yield return null;
                    if (failure != null) { Fail(failure); Application.Quit(); yield break; }
                    File.AppendAllText(timeline, row + "\n");
                    Log("Crime sample " + row.Replace('\t', ' '));
                }
                if (Time.realtimeSinceStartup >= nextReport)
                {
                    LogSimulationState();
                    nextReport = Time.realtimeSinceStartup + 30f;
                }
                yield return null;
            }
            simulation.SimulationPaused = true;
            elapsed = simulation.m_currentFrameIndex - startFrame;
            bool finished = elapsed >= soakFrames;
            ready = false;
            simulation.AddAction(delegate
            {
                try
                {
                    File.AppendAllText(timeline, CityBuilder.SampleCrime(elapsed) + "\n");
                    CityBuilder.WriteCrimeAudit("crime-end");
                }
                catch (Exception exception) { failure = exception; }
                finally { ready = true; }
            });
            while (!ready) yield return null;
            if (failure != null) { Fail(failure); Application.Quit(); yield break; }
            if (!finished)
            {
                Fail(new TimeoutException("Crime soak reached only " + elapsed + " of " + soakFrames + " frames"));
                Application.Quit();
                yield break;
            }
            File.Delete(Path.Combine(Root, "error.txt"));
            Log("CRIME SOAK COMPLETE: " + elapsed + " frames");
            Application.Quit();
        }

        // Runs one step on the simulation thread and waits two ticks past it, as the build batches do. The
        // outcome is left in simulationCompleted; a failure is recorded with Fail.
        private IEnumerator Simulate(Action step)
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            Exception failure = null;
            bool complete = false;
            uint actionTick = uint.MaxValue;
            simulation.AddAction(delegate
            {
                actionTick = simulation.m_currentTickIndex;
                try { step(); }
                catch (Exception exception) { failure = exception; }
                finally { complete = true; }
            });
            while (!complete || simulation.m_currentTickIndex <= actionTick + 1) yield return null;
            simulationCompleted = failure == null;
            if (failure != null) Fail(failure);
        }

        // A photograph of a moment in the soak: the simulation is held while the camera settles, so the planes
        // are still where the sample found them.
        private IEnumerator PhotographAirfieldPaused(string file)
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            simulation.SimulationPaused = true;
            yield return StartCoroutine(PhotographAirfield(file));
            simulation.SimulationPaused = false;
        }

        private IEnumerator PhotographAirfield(string file)
        {
            return PhotographCloseUp("moffett-airfield", file);
        }

        private IEnumerator PhotographCloseUp(string name, string file)
        {
            CameraController camera = UnityEngine.Object.FindObjectOfType<CameraController>();
            if (camera == null) yield break;
            foreach (CloseUp view in CloseUps)
            {
                if (view.Name != name) continue;
                camera.m_maxDistance = 10000;
                camera.m_freeCamera = true;
                yield return StartCoroutine(Photograph(camera, view, file));
            }
        }

        private IEnumerator Photograph(CameraController camera, CloseUp view, string file)
        {
            InfoManager info = Singleton<InfoManager>.instance;
            camera.m_targetPosition = new Vector3(view.X, view.Height, view.Z);
            camera.m_targetSize = view.Distance;
            camera.m_targetAngle = new Vector2(view.Heading, view.Pitch);
            camera.SetOverrideModeOn(camera.m_targetPosition, camera.m_targetAngle, camera.m_targetSize);
            if (view.Underground)
                info.SetCurrentMode(InfoManager.InfoMode.Underground, InfoManager.SubInfoMode.Default);
            yield return new WaitForSeconds(3f);
            Application.CaptureScreenshot(Path.Combine(Root, file + ".png"));
            yield return new WaitForSeconds(3f);
            if (view.Underground)
                info.SetCurrentMode(InfoManager.InfoMode.None, InfoManager.SubInfoMode.Default);
        }

        // Photographs the first metro train in the underground view, with the simulation paused so the train stays
        // in the shot. The game draws a train there as a flat light-grey silhouette in a dark tunnel. A photograph
        // is only a picture: when no train runs yet it is skipped rather than failing.
        private IEnumerator PhotographTrain(CameraController camera, string file)
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            Vector3 centre = Vector3.zero;
            bool found = false, read = false;
            simulation.AddAction(delegate
            {
                Vector3? train = CityBuilder.MetroTrainCentre();
                if (train.HasValue) centre = train.Value;
                found = train.HasValue;
                read = true;
            });
            while (!read) yield return null;
            if (!found)
            {
                Log("No metro train to photograph");
                yield break;
            }
            bool paused = simulation.SimulationPaused;
            simulation.SimulationPaused = true;
            yield return StartCoroutine(Photograph(camera, new CloseUp(file, centre.x, centre.z, 100f, 0f, 60f, true, centre.y), file));
            simulation.SimulationPaused = paused;
        }

        // Read-only: adds the plan's airport to the saved city, lets the native simulation connect it and fly
        // planes to it, records what was built and how the planes behave, and quits without saving, so a trial
        // can never alter a delivered city.
        private IEnumerator AirportTest()
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            yield return StartCoroutine(Simulate(CityBuilder.AddAirport));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            yield return StartCoroutine(AdvanceSimulation(2048, 600f, "Airport settling"));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            // The native network update gives the Airplane Connection its incoming and outgoing flags, which the
            // airport needs to build its connection lines, so it can only link to it after the first settling round.
            yield return StartCoroutine(Simulate(delegate
            {
                CityBuilder.ConnectPowerSupply(true);
                CityBuilder.RefreshStationConnections(true);
            }));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            for (int round = 0; round < 2; round++)
            {
                yield return StartCoroutine(AdvanceSimulation(2048, 600f, "Airport settling"));
                if (!simulationCompleted) { Application.Quit(); yield break; }
                yield return StartCoroutine(Simulate(delegate
                {
                    CityBuilder.ConnectPowerSupply(true);
                    CityBuilder.SettleConnectionPaths();
                }));
                if (!simulationCompleted) { Application.Quit(); yield break; }
            }
            yield return StartCoroutine(Simulate(delegate { CityBuilder.AuditAirport("airport-audit.tsv", "airport-outside.tsv"); }));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            yield return StartCoroutine(Simulate(delegate { CityBuilder.DiagnoseAirportPaths("airport-paths.tsv"); }));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            yield return StartCoroutine(PhotographAirfield("airport-start"));

            uint startFrame = simulation.m_currentFrameIndex;
            simulation.m_dayTimeOffsetFrames = ((SimulationManager.DAYTIME_FRAMES >> 1) -
                startFrame) & (SimulationManager.DAYTIME_FRAMES - 1);
            string timeline = Path.Combine(Root, "airport-timeline.tsv");
            File.WriteAllText(timeline, CityBuilder.AirportTimelineHeader() + "\n");
            UIView.library.Hide("UnlockingPanel");
            simulation.ForcedSimulationPaused = false;
            simulation.SelectedSimulationSpeed = 3;
            simulation.SimulationPaused = false;
            Log("Airport test: " + soakFrames + " frames from frame " + startFrame);
            float deadline = Time.realtimeSinceStartup + 3600f;
            float nextReport = 0;
            uint nextSample = 0;
            uint nextRecord = 0;
            uint nextPhoto = soakFrames / 4;
            int photos = 0;
            uint elapsed = 0;
            string lastCounts = string.Empty;
            bool redirected = false, sawLanding = false, sawBoarding = false;
            Exception failure = null;
            while (elapsed < soakFrames && Time.realtimeSinceStartup < deadline)
            {
                DismissMilestonePause(simulation);
                elapsed = simulation.m_currentFrameIndex - startFrame;
                if (elapsed >= nextSample)
                {
                    nextSample += AirportSampleFrames;
                    uint sampled = elapsed;
                    bool tryRedirect = !redirected;
                    string row = null;
                    string redirect = null;
                    simulation.AddAction(delegate
                    {
                        try
                        {
                            string sample = CityBuilder.SampleAirport(sampled);
                            if (tryRedirect) redirect = CityBuilder.RedirectIncomingPlane();
                            row = sample;
                        }
                        catch (Exception exception) { failure = exception; row = string.Empty; }
                    });
                    while (row == null) yield return null;
                    if (failure != null) { Fail(failure); Application.Quit(); yield break; }
                    // Rows are kept when the planes' states change and otherwise once in a while, so the record
                    // stays short but still shows every landing, boarding and departure.
                    string counts = row.Split('\n')[0].Split('\t')[5];
                    if (sampled >= nextRecord || counts != lastCounts)
                    {
                        nextRecord = sampled + AirportRecordFrames;
                        lastCounts = counts;
                        File.AppendAllText(timeline, row + "\n");
                        Log("Airport sample " + row.Split('\n')[0].Replace('\t', ' '));
                    }
                    if (redirect != null)
                    {
                        redirected = true;
                        File.AppendAllText(timeline, sampled + "\tredirect\t0\t\t\t" + redirect + "\t\t\t\n");
                        Log("Airport redirect at frame " + sampled + ": " + redirect);
                    }
                    if (!sawLanding && !counts.Contains("landing=0"))
                    {
                        sawLanding = true;
                        Log("Airport landing seen at frame " + sampled);
                        yield return StartCoroutine(PhotographAirfieldPaused("airport-landing"));
                    }
                    else if (redirected && !sawBoarding && !counts.Contains("stopped=0"))
                    {
                        sawBoarding = true;
                        Log("Airport boarding seen at frame " + sampled);
                        yield return StartCoroutine(PhotographAirfieldPaused("airport-boarding"));
                    }
                }
                if (elapsed >= nextPhoto && photos < 3)
                {
                    nextPhoto += soakFrames / 4;
                    photos++;
                    yield return StartCoroutine(PhotographAirfield("airport-" + photos));
                }
                if (Time.realtimeSinceStartup >= nextReport)
                {
                    LogSimulationState();
                    nextReport = Time.realtimeSinceStartup + 30f;
                }
                yield return null;
            }
            simulation.SimulationPaused = true;
            elapsed = simulation.m_currentFrameIndex - startFrame;
            yield return StartCoroutine(Simulate(delegate
            {
                File.AppendAllText(timeline, CityBuilder.SampleAirport(elapsed) + "\n");
                CityBuilder.AuditAirport("airport-audit-end.tsv", "airport-outside-end.tsv");
            }));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            if (elapsed < soakFrames)
            {
                Fail(new TimeoutException("Airport test reached only " + elapsed + " of " + soakFrames + " frames"));
                Application.Quit();
                yield break;
            }
            File.Delete(Path.Combine(Root, "error.txt"));
            Log("AIRPORT TEST COMPLETE: " + elapsed + " frames; redirected=" + redirected + ", landing=" + sawLanding +
                ", boarding=" + sawBoarding);
            Application.Quit();
        }

        // Read-only: soaks the metro, adding the plan's metro to the saved city first when it has none (a city built
        // before the metro), lets the native simulation connect it and run trains on it, records what was built and
        // how the trains and their passengers behave, and quits without saving, so a trial can never alter a
        // delivered city. The audit before the soak needs no trains yet; the one after needs them, and the soak
        // must see at least one passenger aboard a metro train.
        private IEnumerator MetroTest()
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            bool existing = false;
            yield return StartCoroutine(Simulate(delegate
            {
                existing = CityBuilder.HasMetro();
                CityBuilder.AuditBuildingNodes("metro-nodes.tsv");
            }));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            Log(existing ? "The saved city already has its metro" : "Adding the metro of the plan to the saved city");
            if (!existing)
            {
                yield return StartCoroutine(Simulate(CityBuilder.AddMetroStations));
                if (!simulationCompleted) { Application.Quit(); yield break; }
                yield return StartCoroutine(Simulate(CityBuilder.CreateMetro));
                if (!simulationCompleted) { Application.Quit(); yield break; }
                yield return StartCoroutine(Simulate(CityBuilder.AddMetroLine));
                if (!simulationCompleted) { Application.Quit(); yield break; }
            }
            for (int round = 0; round < 2; round++)
            {
                yield return StartCoroutine(AdvanceSimulation(2048, 600f, "Metro settling"));
                if (!simulationCompleted) { Application.Quit(); yield break; }
                yield return StartCoroutine(Simulate(delegate
                {
                    CityBuilder.ConnectPowerSupply(true);
                    CityBuilder.SettleTransitPaths(true);
                }));
                if (!simulationCompleted) { Application.Quit(); yield break; }
            }
            int faults = 0;
            yield return StartCoroutine(Simulate(delegate
            {
                CityBuilder.SettleTransitPaths();
                faults = CityBuilder.AuditMetro("metro-audit.tsv", false);
            }));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            Log("Metro audit before the soak: " + faults + " faults");
            yield return StartCoroutine(PhotographCloseUp("vta-metro-downtown", "metro-downtown"));
            yield return StartCoroutine(PhotographCloseUp("vta-metro-moffett-park", "metro-moffett-park"));

            uint startFrame = simulation.m_currentFrameIndex;
            simulation.m_dayTimeOffsetFrames = ((SimulationManager.DAYTIME_FRAMES >> 1) -
                startFrame) & (SimulationManager.DAYTIME_FRAMES - 1);
            string timeline = Path.Combine(Root, "metro-timeline.tsv");
            File.WriteAllText(timeline, CityBuilder.MetroTimelineHeader() + "\n");
            UIView.library.Hide("UnlockingPanel");
            simulation.ForcedSimulationPaused = false;
            simulation.SelectedSimulationSpeed = 3;
            simulation.SimulationPaused = false;
            Log("Metro test: " + soakFrames + " frames from frame " + startFrame);
            float deadline = Time.realtimeSinceStartup + 3600f;
            float nextReport = 0;
            uint nextSample = 0;
            uint nextRecord = 0;
            uint elapsed = 0;
            string lastState = string.Empty;
            int peakRiders = 0, peakCaltrainRiders = 0, peakWaiting = 0, samples = 0, ridingSamples = 0;
            Exception failure = null;
            while (elapsed < soakFrames && Time.realtimeSinceStartup < deadline)
            {
                DismissMilestonePause(simulation);
                elapsed = simulation.m_currentFrameIndex - startFrame;
                if (elapsed >= nextSample)
                {
                    nextSample += MetroSampleFrames;
                    uint sampled = elapsed;
                    string row = null;
                    simulation.AddAction(delegate
                    {
                        try { row = CityBuilder.SampleMetro(sampled); }
                        catch (Exception exception) { failure = exception; row = string.Empty; }
                    });
                    while (row == null) yield return null;
                    if (failure != null) { Fail(failure); Application.Quit(); yield break; }
                    string counts = row.Split('\n')[0].Split('\t')[5];
                    int riders = SummaryField(counts, "riders");
                    samples++;
                    if (riders > 0) ridingSamples++;
                    peakRiders = Math.Max(peakRiders, riders);
                    peakCaltrainRiders = Math.Max(peakCaltrainRiders, SummaryField(counts, "caltrainRiders"));
                    peakWaiting = Math.Max(peakWaiting, SummaryField(counts, "passengersWaiting"));
                    // Rows are kept when the trains' states change and otherwise once in a while, so the record
                    // stays short but still shows every departure, stop and arrival. The passenger counts change
                    // at nearly every sample, so they are left out of what counts as a change.
                    int moving = counts.IndexOf(";riders=", StringComparison.Ordinal);
                    string state = moving < 0 ? counts : counts.Substring(0, moving);
                    if (sampled >= nextRecord || state != lastState)
                    {
                        nextRecord = sampled + MetroRecordFrames;
                        lastState = state;
                        File.AppendAllText(timeline, row + "\n");
                        Log("Metro sample " + row.Split('\n')[0].Replace('\t', ' '));
                    }
                }
                if (Time.realtimeSinceStartup >= nextReport)
                {
                    LogSimulationState();
                    nextReport = Time.realtimeSinceStartup + 30f;
                }
                yield return null;
            }
            simulation.SimulationPaused = true;
            elapsed = simulation.m_currentFrameIndex - startFrame;
            // The game asks again for every line segment's path once in 4096 frames, so a soak of that length always
            // stops mid-request somewhere; settle the paths in the same action, as the build and verify runs do.
            yield return StartCoroutine(Simulate(delegate
            {
                File.AppendAllText(timeline, CityBuilder.SampleMetro(elapsed) + "\n");
                CityBuilder.SettleTransitPaths();
                faults = CityBuilder.AuditMetro("metro-audit-end.tsv", true);
            }));
            if (!simulationCompleted) { Application.Quit(); yield break; }
            if (elapsed < soakFrames)
            {
                Fail(new TimeoutException("Metro test reached only " + elapsed + " of " + soakFrames + " frames"));
                Application.Quit();
                yield break;
            }
            if (faults != 0)
            {
                Fail(new InvalidOperationException("The metro audit found " + faults + " faults after " + elapsed + " frames"));
                Application.Quit();
                yield break;
            }
            string passengers = "peak riders=" + peakRiders + ", samples with riders=" + ridingSamples + " of " + samples +
                ", peak Caltrain riders=" + peakCaltrainRiders + ", peak passengers waiting at a metro stop=" + peakWaiting;
            Log("Metro passengers: " + passengers);
            if (peakRiders == 0)
            {
                Fail(new InvalidOperationException("No passenger boarded a metro train in " + elapsed + " frames (" + passengers + ")"));
                Application.Quit();
                yield break;
            }
            CameraController camera = UnityEngine.Object.FindObjectOfType<CameraController>();
            if (camera != null)
            {
                camera.m_maxDistance = 10000;
                camera.m_freeCamera = true;
                yield return StartCoroutine(PhotographCloseUp("vta-metro-underground", "metro-underground"));
                yield return StartCoroutine(PhotographTrain(camera, "metro-train"));
            }
            File.Delete(Path.Combine(Root, "error.txt"));
            Log("METRO TEST COMPLETE: " + elapsed + " frames, " + passengers);
            Application.Quit();
        }

        // One count of a summary row such as "trains=5;riders=12;passengersWaiting=3", or 0 when it is missing.
        private static int SummaryField(string summary, string key)
        {
            string text = ";" + summary + ";";
            int start = text.IndexOf(";" + key + "=", StringComparison.Ordinal);
            if (start < 0) return 0;
            start += key.Length + 2;
            int value;
            return int.TryParse(text.Substring(start, text.IndexOf(';', start) - start), NumberStyles.None,
                CultureInfo.InvariantCulture, out value) ? value : 0;
        }

        private IEnumerator BuildAndSave()
        {
            LogSimulationState();
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            foreach (Action step in CityBuilder.BuildSteps())
            {
                Exception failure = null;
                bool complete = false;
                uint actionTick = uint.MaxValue;
                simulation.AddAction(delegate
                {
                    actionTick = simulation.m_currentTickIndex;
                    try { step(); }
                    catch (Exception exception) { failure = exception; }
                    finally { complete = true; }
                });
                float stepDeadline = Time.realtimeSinceStartup + 600f;
                float reportAt = Time.realtimeSinceStartup + 20f;
                while (!complete || simulation.m_currentTickIndex <= actionTick + 1)
                {
                    if (Time.realtimeSinceStartup > stepDeadline)
                    {
                        LogSimulationState();
                        Fail(new TimeoutException("Native simulation did not finish an import batch; actionComplete=" + complete +
                            ", actionTick=" + actionTick));
                        yield break;
                    }
                    if (Time.realtimeSinceStartup > reportAt)
                    {
                        LogSimulationState();
                        reportAt += 20f;
                    }
                    yield return null;
                }
                if (failure != null) { Fail(failure); yield break; }
            }
            CameraController camera = UnityEngine.Object.FindObjectOfType<CameraController>();
            if (camera != null)
            {
                camera.m_targetPosition = new Vector3(0, 70, -600);
                camera.m_targetSize = 2800;
                camera.m_targetAngle = new Vector2(0, 65);
            }
            UIView.library.Hide("UnlockingPanel");
            Application.CaptureScreenshot(Path.Combine(Root, "build-overview.png"));
            for (int round = 0; round < 3; round++)
            {
                yield return StartCoroutine(AdvanceSimulation(2048, 600f, "Electricity settling"));
                if (!simulationCompleted) yield break;
                Exception failure = null;
                bool complete = false;
                uint connectionTick = uint.MaxValue;
                simulation.AddAction(delegate
                {
                    connectionTick = simulation.m_currentTickIndex;
                    try { CityBuilder.ConnectPowerSupply(true); }
                    catch (Exception exception) { failure = exception; }
                    finally { complete = true; }
                });
                while (!complete || simulation.m_currentTickIndex <= connectionTick + 1) yield return null;
                if (failure != null) { Fail(failure); yield break; }
                complete = false;
                uint repairTick = uint.MaxValue;
                simulation.AddAction(delegate
                {
                    repairTick = simulation.m_currentTickIndex;
                    try { CityBuilder.RepairLots(); }
                    catch (Exception exception) { failure = exception; }
                    finally { complete = true; }
                });
                while (!complete || simulation.m_currentTickIndex <= repairTick + 1) yield return null;
                if (failure != null) { Fail(failure); yield break; }
            }
            bool pathsReady = false;
            Exception pathFailure = null;
            simulation.AddAction(delegate
            {
                try { CityBuilder.SettleTransitPaths(true); }
                catch (Exception exception) { pathFailure = exception; }
                finally { pathsReady = true; }
            });
            while (!pathsReady) yield return null;
            if (pathFailure != null) { Fail(pathFailure); yield break; }
            yield return StartCoroutine(AdvanceSimulation(12288, 1800f, "Service and transport settling"));
            if (!simulationCompleted) yield break;
            bool growthReady = false;
            Exception growthFailure = null;
            uint growthTick = uint.MaxValue;
            simulation.AddAction(delegate
            {
                growthTick = simulation.m_currentTickIndex;
                try { CityBuilder.FinalizeGrowth(); }
                catch (Exception exception) { growthFailure = exception; }
                finally { growthReady = true; }
            });
            while (!growthReady || simulation.m_currentTickIndex <= growthTick + 1) yield return null;
            if (growthFailure != null) { Fail(growthFailure); yield break; }
            yield return StartCoroutine(AdvanceSimulation(512, 180f, "Final service settling"));
            if (!simulationCompleted) yield break;
            yield return StartCoroutine(SettlePowerGrid(true));
            if (!simulationCompleted) yield break;
            Exception verificationFailure = null;
            bool verificationComplete = false;
            simulation.AddAction(delegate
            {
                try { CityBuilder.AuditLots(); CityBuilder.Verify(); }
                catch (Exception exception) { verificationFailure = exception; }
                finally { verificationComplete = true; }
            });
            while (!verificationComplete) yield return null;
            if (verificationFailure != null)
            {
                Fail(verificationFailure);
                yield return StartCoroutine(SaveCity(false, true));
                yield break;
            }
            yield return StartCoroutine(SaveCity());
        }

        private IEnumerator AdvanceSimulation(uint frames, float timeout, string label)
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            uint start = simulation.m_currentFrameIndex;
            simulation.SelectedSimulationSpeed = 3;
            simulation.ForcedSimulationPaused = false;
            simulation.SimulationPaused = false;
            simulationCompleted = false;
            float deadline = Time.realtimeSinceStartup + timeout;
            float nextReport = 0;
            while (simulation.m_currentFrameIndex - start < frames && Time.realtimeSinceStartup < deadline)
            {
                DismissMilestonePause(simulation);
                if (Time.realtimeSinceStartup >= nextReport)
                {
                    LogSimulationState();
                    nextReport = Time.realtimeSinceStartup + 30f;
                }
                yield return null;
            }
            simulation.SimulationPaused = true;
            simulationCompleted = simulation.m_currentFrameIndex - start >= frames;
            Log(label + ": " + (simulation.m_currentFrameIndex - start) + " actual simulation frames");
            if (!simulationCompleted) Fail(new TimeoutException(label + " did not advance enough simulation frames"));
        }

        private static void DismissMilestonePause(SimulationManager simulation)
        {
            if (!simulation.ForcedSimulationPaused) return;
            UIView.library.Hide("UnlockingPanel");
            simulation.ForcedSimulationPaused = false;
        }

        // Newly grown buildings are electrified a grid cycle or two after they appear, so the last power check
        // waits for the grid to catch up. Modes that change the city also connect any building that is still
        // unsupplied; a verification reload only waits, and whatever remains is left for Verify to report.
        private IEnumerator SettlePowerGrid(bool repair)
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            simulationCompleted = true;
            for (int round = 1; round <= 6; round++)
            {
                int unsupplied = -1;
                Exception failure = null;
                simulation.AddAction(delegate
                {
                    try
                    {
                        unsupplied = CityBuilder.CountUnsuppliedBuildings();
                        if (unsupplied != 0 && repair) CityBuilder.ConnectPowerSupply(true);
                    }
                    catch (Exception exception) { failure = exception; unsupplied = 0; }
                });
                while (unsupplied < 0) yield return null;
                if (failure != null) { simulationCompleted = false; Fail(failure); yield break; }
                Log("Electricity grid check " + round + ": " + unsupplied + " buildings not yet supplied");
                if (unsupplied == 0 || round == 6) yield break;
                yield return StartCoroutine(AdvanceSimulation(512, 180f, "Electricity propagation"));
                if (!simulationCompleted) yield break;
            }
        }

        private IEnumerator SaveCity(bool seed = false, bool checkpoint = false)
        {
            yield return new WaitForSeconds(3f);
            string saveName = (seed ? "Mountain View Initialization " :
                checkpoint ? "Mountain View Integration " : "Mountain View Recreation ") +
                DateTime.Now.ToString("yyyyMMdd-HHmmss");
            SavePanel panel = UIView.library.Get<SavePanel>("SavePanel");
            if (panel == null) panel = UnityEngine.Object.FindObjectOfType<SavePanel>();
            if (panel == null || !panel.SaveGame(saveName))
            {
                Fail(new InvalidOperationException("Native save request was not accepted"));
                yield break;
            }
            string path = Path.Combine(DataLocation.saveLocation, saveName + ".crp");
            float deadline = Time.realtimeSinceStartup + 180f;
            while (!File.Exists(path) && Time.realtimeSinceStartup < deadline) yield return null;
            if (!File.Exists(path))
            {
                Fail(new IOException("Native city save did not appear within 180 seconds"));
                yield break;
            }
            yield return new WaitForSeconds(10f);
            Log((checkpoint ? "CHECKPOINT " : "SAVED ") + path + " (" + new FileInfo(path).Length + " bytes)");
            if (checkpoint)
            {
                File.WriteAllText(Path.Combine(Root, "integration-save-name.txt"), saveName);
                Log("INTEGRATION CHECKPOINT ONLY: verification failed; the delivered save is unchanged");
                Application.Quit();
                yield break;
            }
            if (seed)
            {
                File.WriteAllLines(Path.Combine(Root, "initialization-save.txt"), new string[] { saveName, RunIdentifier });
                Log("INITIALIZATION READY: request build again in a fresh game process to avoid retaining two loaded cities");
                Application.Quit();
                yield break;
            }
            File.WriteAllText(Path.Combine(Root, "save-name.txt"), saveName);
            File.Delete(Path.Combine(Root, "error.txt"));
            Application.Quit();
        }

        private static void LogSimulationState()
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            LoadingManager loading = Singleton<LoadingManager>.instance;
            Log("Simulation: frame=" + simulation.m_currentFrameIndex + ", tick=" + simulation.m_currentTickIndex +
                ", paused=" + simulation.SimulationPaused + ", forced=" + simulation.ForcedSimulationPaused +
                ", speed=" + simulation.SelectedSimulationSpeed + ", finalSpeed=" + simulation.FinalSimulationSpeed +
                ", loaded=" + loading.m_simulationDataLoaded + ", complete=" + loading.m_loadingComplete);
            FastList<ISimulationManager> managers = (FastList<ISimulationManager>)typeof(SimulationManager)
                .GetField("m_managers", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            FieldInfo timerField = typeof(ThreadProfiler).GetField("m_stopwatch", BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < managers.m_size; i++)
            {
                ThreadProfiler profiler = managers.m_buffer[i].GetSimulationProfiler();
                System.Diagnostics.Stopwatch timer = (System.Diagnostics.Stopwatch)timerField.GetValue(profiler);
                if (timer.IsRunning && timer.ElapsedMilliseconds > 2000)
                    Log("Busy manager: " + managers.m_buffer[i].GetName() + " (" + timer.ElapsedMilliseconds + " ms)");
            }
        }

        private static void DumpPrefabs()
        {
            using (StreamWriter writer = new StreamWriter(Path.Combine(Root, "prefabs.tsv")))
            {
                for (uint i = 0; i < PrefabCollection<NetInfo>.LoadedCount(); i++)
                {
                    NetInfo info = PrefabCollection<NetInfo>.GetLoaded(i);
                    if (info != null)
                        writer.WriteLine("NET\t" + info.name + "\t" + info.m_netAI.GetType().Name + "\t" + info.m_halfWidth);
                }
                for (uint i = 0; i < PrefabCollection<BuildingInfo>.LoadedCount(); i++)
                {
                    BuildingInfo info = PrefabCollection<BuildingInfo>.GetLoaded(i);
                    if (info != null)
                        writer.WriteLine("BUILDING\t" + info.name + "\t" + info.m_buildingAI.GetType().Name +
                            "\t" + info.m_class.m_service + "\t" + info.m_class.m_subService +
                            "\t" + info.m_class.m_level + "\t" + info.m_cellWidth + "\t" + info.m_cellLength);
                }
                for (uint i = 0; i < PrefabCollection<TreeInfo>.LoadedCount(); i++)
                {
                    TreeInfo info = PrefabCollection<TreeInfo>.GetLoaded(i);
                    if (info != null) writer.WriteLine("TREE\t" + info.name);
                }
            }
            DumpCatalog();
            Log("Exported installed prefab inventory");
        }

        private static void DumpCatalog()
        {
            XmlDocument document = new XmlDocument();
            XmlElement root = document.CreateElement("catalog");
            root.SetAttribute("exportedAtUtc", DateTime.UtcNow.ToString("o"));
            document.AppendChild(root);
            XmlElement networks = document.CreateElement("networks");
            root.AppendChild(networks);
            for (uint i = 0; i < PrefabCollection<NetInfo>.LoadedCount(); i++)
            {
                NetInfo info = PrefabCollection<NetInfo>.GetLoaded(i);
                if (info == null) continue;
                XmlElement item = document.CreateElement("network");
                networks.AppendChild(item);
                item.SetAttribute("name", info.name);
                item.SetAttribute("ai", info.m_netAI.GetType().Name);
                item.SetAttribute("halfWidth", info.m_halfWidth.ToString(CultureInfo.InvariantCulture));
                item.SetAttribute("requiredExpansion", info.m_requiredExpansion.ToString());
                item.SetAttribute("layer", info.m_class.m_layer.ToString());
                item.SetAttribute("useFixedHeight", info.m_useFixedHeight.ToString());
                item.SetAttribute("followTerrain", info.m_followTerrain.ToString());
                item.SetAttribute("flattenTerrain", info.m_flattenTerrain.ToString());
                item.SetAttribute("snapBuildingNodes", info.m_snapBuildingNodes.ToString());
                item.SetAttribute("maxSlope", info.m_maxSlope.ToString(CultureInfo.InvariantCulture));
                if (info.m_lanes == null) continue;
                foreach (NetInfo.Lane lane in info.m_lanes)
                {
                    XmlElement entry = document.CreateElement("lane");
                    item.AppendChild(entry);
                    entry.SetAttribute("type", lane.m_laneType.ToString());
                    entry.SetAttribute("vehicle", lane.m_vehicleType.ToString());
                    entry.SetAttribute("direction", lane.m_finalDirection.ToString());
                    entry.SetAttribute("stop", lane.m_stopType.ToString());
                    entry.SetAttribute("position", lane.m_position.ToString(CultureInfo.InvariantCulture));
                }
            }
            XmlElement buildings = document.CreateElement("buildings");
            root.AppendChild(buildings);
            for (uint i = 0; i < PrefabCollection<BuildingInfo>.LoadedCount(); i++)
            {
                BuildingInfo info = PrefabCollection<BuildingInfo>.GetLoaded(i);
                if (info == null || info.m_buildingAI == null) continue;
                XmlElement item = document.CreateElement("building");
                buildings.AppendChild(item);
                item.SetAttribute("name", info.name);
                item.SetAttribute("ai", info.m_buildingAI.GetType().Name);
                item.SetAttribute("service", info.m_class.m_service.ToString());
                item.SetAttribute("subservice", info.m_class.m_subService.ToString());
                item.SetAttribute("level", info.m_class.m_level.ToString());
                item.SetAttribute("width", info.m_cellWidth.ToString());
                item.SetAttribute("depth", info.m_cellLength.ToString());
                item.SetAttribute("zoningMode", info.m_zoningMode.ToString());
                item.SetAttribute("placementMode", info.m_placementMode.ToString());
                item.SetAttribute("requiredExpansion", info.m_requiredExpansion.ToString());
                item.SetAttribute("placementOffset", info.m_placementOffset.ToString(CultureInfo.InvariantCulture));
                foreach (FieldInfo field in info.m_buildingAI.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (field.FieldType.IsPrimitive || field.FieldType.IsEnum)
                        item.SetAttribute(field.Name, Convert.ToString(field.GetValue(info.m_buildingAI), CultureInfo.InvariantCulture));
                }
                DepotAI depot = info.m_buildingAI as DepotAI;
                if (depot != null && depot.m_transportInfo != null)
                    item.SetAttribute("transport", depot.m_transportInfo.m_transportType.ToString());
                WaterFacilityAI water = info.m_buildingAI as WaterFacilityAI;
                if (water != null)
                {
                    item.SetAttribute("waterOffsetX", water.m_waterLocationOffset.x.ToString(CultureInfo.InvariantCulture));
                    item.SetAttribute("waterOffsetY", water.m_waterLocationOffset.y.ToString(CultureInfo.InvariantCulture));
                    item.SetAttribute("waterOffsetZ", water.m_waterLocationOffset.z.ToString(CultureInfo.InvariantCulture));
                }
                if (info.m_paths != null)
                    foreach (BuildingInfo.PathInfo path in info.m_paths)
                    {
                        NetInfo net = path.m_finalNetInfo ?? path.m_netInfo;
                        if (net == null || path.m_nodes == null) continue;
                        XmlElement entry = document.CreateElement("path");
                        item.AppendChild(entry);
                        entry.SetAttribute("network", net.name);
                        foreach (Vector3 point in path.m_nodes)
                        {
                            XmlElement node = document.CreateElement("node");
                            entry.AppendChild(node);
                            node.SetAttribute("x", point.x.ToString(CultureInfo.InvariantCulture));
                            node.SetAttribute("y", point.y.ToString(CultureInfo.InvariantCulture));
                            node.SetAttribute("z", point.z.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                if (info.m_subBuildings != null)
                    foreach (BuildingInfo.SubInfo sub in info.m_subBuildings)
                    {
                        if (sub.m_buildingInfo == null) continue;
                        XmlElement entry = document.CreateElement("subbuilding");
                        item.AppendChild(entry);
                        entry.SetAttribute("name", sub.m_buildingInfo.name);
                        entry.SetAttribute("x", sub.m_position.x.ToString(CultureInfo.InvariantCulture));
                        entry.SetAttribute("y", sub.m_position.y.ToString(CultureInfo.InvariantCulture));
                        entry.SetAttribute("z", sub.m_position.z.ToString(CultureInfo.InvariantCulture));
                        entry.SetAttribute("angle", sub.m_angle.ToString(CultureInfo.InvariantCulture));
                        entry.SetAttribute("fixedHeight", sub.m_fixedHeight.ToString());
                    }
            }
            document.Save(Path.Combine(Root, "native-catalog.xml"));
        }

        public static void Fail(Exception exception)
        {
            Log("ERROR " + exception);
            File.WriteAllText(Path.Combine(Root, "error.txt"), exception.ToString());
            Debug.LogException(exception);
        }
    }
}
