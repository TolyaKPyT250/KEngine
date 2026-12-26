using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using KEngine.Player;

public sealed class ShuntGameController : IKEngineScript
{
    private sealed class SaveData
    {
        public Vector3 PlayerPosition { get; set; }
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float Battery { get; set; }
        public int Batteries { get; set; }
        public int Fuses { get; set; }
        public bool PowerRestored { get; set; }
        public List<string> CollectedItems { get; set; } = new();
    }

    private SceneObject? player;
    private SceneObject? camera;
    private SceneObject? flashlight;
    private SceneObject? exitDoor;
    private SceneObject? exitVisual;
    private SceneObject? fusePanel;
    private SceneObject? patrol;
    private SceneObject? saveStation;
    private readonly List<SceneObject> uvMarks = new();
    private readonly HashSet<string> collectedItems = new(StringComparer.OrdinalIgnoreCase);

    private float yaw;
    private float pitch;
    private float verticalVelocity;
    private float battery = 100f;
    private int batteries;
    private int fuses;
    private bool flashlightOn;
    private bool uvMode;
    private bool crouched;
    private bool paused;
    private bool powerRestored;
    private bool completed;
    private float alertCooldown;
    private float patrolDirection = 1f;
    private float statusTimer;
    private string statusMessage = "";
    private string currentInteraction = "";
    private string inventorySummary = "FUSES 0/2  |  BATTERIES 0";
    private Vector3 playerStart;
    private Vector3 patrolStart;
    private Vector3 doorClosedPosition;
    private string savePath = "";

    public void Start(GameScriptContext context)
    {
        player = context.FindObject("Player");
        camera = context.FindObject("Main Camera");
        flashlight = context.FindObject("Flashlight");
        exitDoor = context.FindObject("Exit Door");
        exitVisual = context.FindObject("DoorGermo Visual");
        fusePanel = context.FindObject("Fuse Panel");
        patrol = context.FindObject("Security Scanner");
        saveStation = context.FindObject("Save Station");
        uvMarks.AddRange(context.FindByTag("UV_MARK"));

        if (player is null || camera is null || flashlight is null || exitDoor is null ||
            fusePanel is null || patrol is null || saveStation is null)
            throw new InvalidOperationException("SHUNT scene is missing one or more required objects.");

        playerStart = player.Position;
        patrolStart = patrol.Position;
        doorClosedPosition = exitDoor.Position;
        savePath = Path.Combine(context.PersistentDataPath, "shunt-save.json");
        Directory.CreateDirectory(context.PersistentDataPath);

        camera.FieldOfView = 72f;
        flashlight.Visible = false;
        flashlight.LightEnabled = false;
        SetStatus("You are in the maintenance wing. Restore power to open the exit.", 6f);
        context.Hud.Objective = "Find two fuse cartridges. Restore power at the breaker, then open the exit.";
        context.Hud.Status = "WASD move  |  Mouse look  |  E interact  |  F flashlight  |  R UV mode";
        context.SetCursorCaptured(true);
        LoadSave(context);
        UpdateHud(context);
        context.Log("SHUNT / KEngine transfer started.");
        context.Log("This build ports the first maintenance-wing exploration segment. No combat system is included.");
    }

    public void Update(GameScriptContext context)
    {
        if (player is null || camera is null || flashlight is null || completed)
            return;

        float dt = context.DeltaTime;
        statusTimer = MathF.Max(0f, statusTimer - dt);
        alertCooldown = MathF.Max(0f, alertCooldown - dt);

        if (context.Input.IsKeyPressed(GameKey.Escape))
        {
            paused = !paused;
            context.Hud.IsPaused = paused;
            context.SetCursorCaptured(!paused);
            context.Hud.Status = paused ? "Paused. Press Escape to continue." : "";
            return;
        }

        if (paused)
            return;

        UpdateLookAndMovement(context, dt);
        UpdateFlashlight(context, dt);
        UpdatePatrol(context, dt);
        UpdateInteractionPrompt(context);
        UpdateHud(context);

        if (context.Input.IsKeyPressed(GameKey.E))
        {
            if (context.Hud.NoteOpen)
            {
                context.Hud.NoteOpen = false;
                context.Hud.NoteTitle = "";
                context.Hud.NoteText = "";
            }
            else
            {
                Interact(context);
            }
        }

        if (context.Input.IsKeyPressed(GameKey.Q))
            RechargeFlashlight(context);

        if (statusTimer <= 0f && !string.IsNullOrEmpty(statusMessage))
        {
            statusMessage = "";
            context.Hud.Status = "";
        }
    }

    private void UpdateLookAndMovement(GameScriptContext context, float dt)
    {
        if (player is null || camera is null || flashlight is null)
            return;

        var mouse = context.Input.MouseDelta;
        yaw += mouse.X * 0.12f;
        pitch = Math.Clamp(pitch - mouse.Y * 0.12f, -82f, 82f);

        if (context.Input.IsKeyPressed(GameKey.C))
            crouched = !crouched;

        float yawRadians = yaw * MathF.PI / 180f;
        var forward = new Vector3(-MathF.Sin(yawRadians), 0f, -MathF.Cos(yawRadians));
        var right = new Vector3(MathF.Cos(yawRadians), 0f, -MathF.Sin(yawRadians));

        float x = 0f;
        float z = 0f;
        if (context.Input.IsKeyDown(GameKey.W) || context.Input.IsKeyDown(GameKey.Up)) z += 1f;
        if (context.Input.IsKeyDown(GameKey.S) || context.Input.IsKeyDown(GameKey.Down)) z -= 1f;
        if (context.Input.IsKeyDown(GameKey.A) || context.Input.IsKeyDown(GameKey.Left)) x -= 1f;
        if (context.Input.IsKeyDown(GameKey.D) || context.Input.IsKeyDown(GameKey.Right)) x += 1f;

        var planar = forward * z + right * x;
        if (planar.LengthSquared() > 0.001f)
            planar = Vector3.Normalize(planar);

        bool sprinting = context.Input.IsKeyDown(GameKey.Shift) && !crouched;
        float speed = crouched ? 1.2f : sprinting ? 4.2f : 2.5f;

        verticalVelocity -= 9.81f * dt;
        var desiredMovement = planar * speed * dt + Vector3.UnitY * verticalVelocity * dt;
        var actualMovement = context.MoveWithCollisions(player, desiredMovement);

        if (desiredMovement.Y < 0f && actualMovement.Y > desiredMovement.Y + 0.0001f)
            verticalVelocity = 0f;

        float cameraHeight = crouched ? 1.0f : 1.62f;
        camera.Position = player.Position + new Vector3(0f, cameraHeight, 0f);
        camera.Rotation = new Vector3(pitch, yaw, 0f);
        flashlight.Position = camera.Position + forward * 0.16f - Vector3.UnitY * 0.08f;
        flashlight.Rotation = camera.Rotation;
    }

    private void UpdateFlashlight(GameScriptContext context, float dt)
    {
        if (flashlight is null)
            return;

        if (context.Input.IsKeyPressed(GameKey.F))
        {
            if (!flashlightOn && battery <= 0f)
            {
                SetStatus("The flashlight battery is empty. Find or use a spare battery.", 3f);
            }
            else
            {
                flashlightOn = !flashlightOn;
                if (!flashlightOn)
                    uvMode = false;
            }
        }

        if (context.Input.IsKeyPressed(GameKey.R) && flashlightOn)
            uvMode = !uvMode;

        if (flashlightOn)
        {
            float drain = uvMode ? 2.2f : 1.5f;
            battery = MathF.Max(0f, battery - drain * dt);
            if (battery <= 0f)
            {
                flashlightOn = false;
                uvMode = false;
                SetStatus("Flashlight battery depleted.", 3f);
            }
        }

        flashlight.Visible = flashlightOn;
        flashlight.LightEnabled = flashlightOn;
        flashlight.LightRange = uvMode ? 8.5f : 13f;
        flashlight.LightAngle = uvMode ? 35f : 58f;
        flashlight.LightIntensity = uvMode ? 2.0f : 2.8f;
        flashlight.Color = uvMode
            ? new Vector4(0.45f, 0.42f, 1f, 1f)
            : new Vector4(1f, 0.90f, 0.72f, 1f);

        foreach (var mark in uvMarks)
            mark.Visible = uvMode;

        context.Hud.BatteryPercent = battery / 100f;
        context.Hud.FlashlightLabel = !flashlightOn ? "OFF" : uvMode ? "UV" : "NORMAL";
    }

    private void UpdatePatrol(GameScriptContext context, float dt)
    {
        if (patrol is null || player is null || camera is null)
            return;

        var position = patrol.Position;
        position.X += patrolDirection * 1.15f * dt;
        if (position.X > patrolStart.X + 3.2f)
        {
            position.X = patrolStart.X + 3.2f;
            patrolDirection = -1f;
        }
        else if (position.X < patrolStart.X - 3.2f)
        {
            position.X = patrolStart.X - 3.2f;
            patrolDirection = 1f;
        }

        patrol.Position = position;
        patrol.Rotation = new Vector3(0f, patrolDirection > 0f ? 90f : -90f, 0f);

        Vector3 toPlayer = player.Position - patrol.Position;
        float distance = toPlayer.Length();
        if (distance > (crouched ? 4.5f : 8f) || distance < 0.001f)
            return;

        var scanDirection = patrolDirection > 0f ? Vector3.UnitX : -Vector3.UnitX;
        float facing = Vector3.Dot(scanDirection, Vector3.Normalize(toPlayer));
        if (facing < 0.55f)
            return;

        var hit = context.Raycast(patrol.Position + new Vector3(0f, 0.7f, 0f),
            Vector3.Normalize(toPlayer), distance + 0.1f, patrol);
        if (hit is not null && hit.Object == player && alertCooldown <= 0f)
        {
            alertCooldown = 4f;
            SetStatus("SECURITY SCAN: movement detected. Break line of sight and wait for the sweep to pass.", 4f);
            context.Log("Patrol scanner detected movement. The scanner is non-lethal; move behind cover.");
        }
    }

    private void UpdateInteractionPrompt(GameScriptContext context)
    {
        if (camera is null)
            return;

        var direction = ForwardFromRotation(camera.Rotation);
        var hit = context.Raycast(camera.Position, direction, 3.2f, player);
        if (hit is null || string.IsNullOrWhiteSpace(hit.Object.InteractionType))
        {
            currentInteraction = "";
            context.Hud.InteractionPrompt = "";
            return;
        }

        currentInteraction = hit.Object.Id.ToString();
        string text = !string.IsNullOrWhiteSpace(hit.Object.InteractionPrompt)
            ? hit.Object.InteractionPrompt
            : string.IsNullOrWhiteSpace(hit.Object.InteractionText) ? "Interact" : hit.Object.InteractionText;
        context.Hud.InteractionPrompt = $"[E] {text}";
    }

    private void Interact(GameScriptContext context)
    {
        if (camera is null || player is null)
            return;

        var hit = context.Raycast(camera.Position, ForwardFromRotation(camera.Rotation), 3.2f, player);
        var target = hit?.Object;
        if (target is null || string.IsNullOrWhiteSpace(target.InteractionType))
            return;

        switch (target.InteractionType)
        {
            case "Battery":
                if (collectedItems.Add(target.Id.ToString()))
                {
                    batteries++;
                    target.Visible = false;
                    SetStatus("Spare battery collected. Press Q to recharge the flashlight.", 3f);
                }
                break;

            case "Fuse":
                if (collectedItems.Add(target.Id.ToString()))
                {
                    fuses++;
                    target.Visible = false;
                    SetStatus($"Fuse cartridge collected: {fuses}/2.", 3f);
                    context.Log($"Fuse collected. Current count: {fuses}/2.");
                }
                break;

            case "Note":
            case "Terminal":
                context.Hud.NoteOpen = true;
                context.Hud.NoteTitle = target.Name;
                context.Hud.NoteText = target.InteractionText;
                break;

            case "FusePanel":
                if (!powerRestored)
                {
                    if (fuses < 2)
                    {
                        SetStatus($"Breaker cannot be reset. Missing fuse cartridges: {2 - fuses}.", 3f);
                    }
                    else
                    {
                        powerRestored = true;
                        if (fusePanel is not null)
                            fusePanel.Color = new Vector4(0.12f, 0.85f, 0.5f, 1f);
                        if (exitDoor is not null)
                        {
                            exitDoor.Visible = false;
                            exitDoor.ColliderEnabled = false;
                        }
                        if (exitVisual is not null)
                            exitVisual.Visible = false;
                        SetStatus("LOCAL POWER RESTORED. Emergency access gate is now unlocked.", 5f);
                        context.Hud.Objective = "Proceed through the open access gate and reach the elevator.";
                        context.Log("Breaker reset. Emergency access gate unlocked.");
                        SaveGame(context);
                    }
                }
                else
                {
                    SetStatus("The breaker is already online.", 2f);
                }
                break;

            case "SaveStation":
                SaveGame(context);
                SetStatus("Progress saved at the station.", 3f);
                break;

            case "Exit":
                if (!powerRestored)
                {
                    SetStatus("The exit gate has no power. Restore the breaker first.", 3f);
                }
                else
                {
                    completed = true;
                    context.SetCursorCaptured(false);
                    context.Hud.Objective = "Maintenance wing cleared.";
                    SetStatus("AREA CLEARED. SHUNT / KENGINE PORT — FIRST SECTION COMPLETE.", 999f);
                    context.Log("First SHUNT section completed.");
                }
                break;

            case "HideSpot":
                crouched = true;
                SetStatus("You are crouched behind cover. The patrol sweep is passing.", 3f);
                break;

            default:
                SetStatus("This interaction is not implemented in the KEngine port yet.", 2f);
                break;
        }

        UpdateInventorySummary(context);
        UpdateHud(context);
    }

    private void RechargeFlashlight(GameScriptContext context)
    {
        if (batteries <= 0)
        {
            SetStatus("No spare batteries in inventory.", 2.5f);
            return;
        }

        batteries--;
        battery = 100f;
        SetStatus("Flashlight battery replaced.", 2.5f);
        UpdateInventorySummary(context);
    }

    private void UpdateInventorySummary(GameScriptContext context)
    {
        inventorySummary = $"FUSES {fuses}/2   |   BATTERIES {batteries}";
        context.Hud.InventoryText = inventorySummary;
    }

    private void UpdateHud(GameScriptContext context)
    {
        context.Hud.BatteryPercent = battery / 100f;
        context.Hud.FlashlightLabel = !flashlightOn ? "OFF" : uvMode ? "UV" : "NORMAL";
        context.Hud.InventoryText = inventorySummary;
        if (statusTimer > 0f)
            context.Hud.Status = statusMessage;
        else
            context.Hud.Status = "";
    }

    private void SetStatus(string message, float seconds)
    {
        statusMessage = message;
        statusTimer = seconds;
    }

    private void SaveGame(GameScriptContext context)
    {
        try
        {
            var data = new SaveData
            {
                PlayerPosition = player?.Position ?? playerStart,
                Yaw = yaw,
                Pitch = pitch,
                Battery = battery,
                Batteries = batteries,
                Fuses = fuses,
                PowerRestored = powerRestored,
                CollectedItems = collectedItems.ToList()
            };
            File.WriteAllText(savePath, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true }));
            context.Log("Saved SHUNT progress to " + savePath);
        }
        catch (Exception ex)
        {
            context.Log("Save failed: " + ex.GetBaseException().Message);
            SetStatus("Could not save progress: " + ex.GetBaseException().Message, 4f);
        }
    }

    private void LoadSave(GameScriptContext context)
    {
        if (!File.Exists(savePath) || player is null)
            return;

        try
        {
            var data = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(savePath), new JsonSerializerOptions { IncludeFields = true });
            if (data is null)
                return;

            player.Position = data.PlayerPosition;
            yaw = data.Yaw;
            pitch = data.Pitch;
            battery = Math.Clamp(data.Battery, 0f, 100f);
            batteries = Math.Max(0, data.Batteries);
            fuses = Math.Clamp(data.Fuses, 0, 2);
            powerRestored = data.PowerRestored;
            foreach (string item in data.CollectedItems)
                collectedItems.Add(item);

            foreach (var obj in context.Objects)
                if (collectedItems.Contains(obj.Id.ToString()))
                    obj.Visible = false;

            if (powerRestored)
            {
                if (exitDoor is not null)
                {
                    exitDoor.Visible = false;
                    exitDoor.ColliderEnabled = false;
                }
                if (exitVisual is not null)
                    exitVisual.Visible = false;
            }

            SetStatus("Saved progress restored.", 3f);
        }
        catch (Exception ex)
        {
            context.Log("Could not load save: " + ex.GetBaseException().Message);
        }
    }

    private static Vector3 ForwardFromRotation(Vector3 rotation)
    {
        float yaw = rotation.Y * MathF.PI / 180f;
        float pitch = rotation.X * MathF.PI / 180f;
        float cosPitch = MathF.Cos(pitch);
        return Vector3.Normalize(new Vector3(
            -MathF.Sin(yaw) * cosPitch,
            MathF.Sin(pitch),
            -MathF.Cos(yaw) * cosPitch));
    }
}
