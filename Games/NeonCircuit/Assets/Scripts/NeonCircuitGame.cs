using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using KEngine.Player;

public sealed class NeonCircuitGame : IKEngineScript
{
    private SceneObject? player;
    private SceneObject? mainCamera;
    private SceneObject? exitGate;
    private SceneObject? drone;
    private List<SceneObject> walls = new();
    private List<SceneObject> cores = new();
    private Vector3 spawnPosition;
    private int collected;
    private int lives = 3;
    private float droneDirection = 1f;
    private float hitCooldown;
    private bool finished;
    private float titleTimer;

    public void Start(GameScriptContext context)
    {
        player = context.FindObject("Player");
        mainCamera = context.FindObject("Main Camera");
        exitGate = context.FindObject("Exit Gate");
        drone = context.FindObject("Patrol Drone");
        walls = context.FindByTag("Wall").ToList();
        cores = context.FindByTag("Core").ToList();

        if (player is null || exitGate is null || drone is null || mainCamera is null)
            throw new InvalidOperationException("Neon Circuit scene is missing Player, Main Camera, Patrol Drone or Exit Gate.");

        spawnPosition = player.Position;
        context.Log("NEON CIRCUIT online.");
        context.Log("Collect all 5 energy cores, avoid the red patrol drone and reach the green exit.");
        context.Log("Move: WASD / arrows. Hold Shift to sprint.");
        UpdateWindowTitle(context);
    }

    public void Update(GameScriptContext context)
    {
        if (finished || player is null || exitGate is null || drone is null)
            return;

        float dt = context.DeltaTime;
        hitCooldown = MathF.Max(0f, hitCooldown - dt);

        MovePlayer(context, dt);
        MoveDrone(dt);
        CollectCores(context);
        CheckDroneCollision(context);
        CheckExit(context);

        titleTimer -= dt;
        if (titleTimer <= 0f)
        {
            UpdateWindowTitle(context);
            titleTimer = 0.15f;
        }
    }

    private void MovePlayer(GameScriptContext context, float dt)
    {
        if (player is null)
            return;

        var input = context.Input;
        float x = 0f;
        float z = 0f;

        if (input.IsKeyDown(GameKey.A) || input.IsKeyDown(GameKey.Left)) x -= 1f;
        if (input.IsKeyDown(GameKey.D) || input.IsKeyDown(GameKey.Right)) x += 1f;
        if (input.IsKeyDown(GameKey.W) || input.IsKeyDown(GameKey.Up)) z -= 1f;
        if (input.IsKeyDown(GameKey.S) || input.IsKeyDown(GameKey.Down)) z += 1f;

        var direction = new Vector2(x, z);
        if (direction.LengthSquared() < 0.001f)
            return;

        direction = Vector2.Normalize(direction);
        float speed = input.IsKeyDown(GameKey.Shift) ? 6.5f : 4.2f;

        // Resolve X and Z independently so the player can slide along walls.
        var position = player.Position;
        position.X += direction.X * speed * dt;
        player.Position = position;
        if (walls.Any(wall => context.OverlapsXZ(player, wall, 0.04f)))
        {
            position.X -= direction.X * speed * dt;
            player.Position = position;
        }

        position.Z += direction.Y * speed * dt;
        player.Position = position;
        if (walls.Any(wall => context.OverlapsXZ(player, wall, 0.04f)))
        {
            position.Z -= direction.Y * speed * dt;
            player.Position = position;
        }
    }

    private void MoveDrone(float dt)
    {
        if (drone is null)
            return;

        var position = drone.Position;
        position.X += droneDirection * 2.0f * dt;

        if (position.X > 2.3f)
        {
            position.X = 2.3f;
            droneDirection = -1f;
        }
        else if (position.X < -0.8f)
        {
            position.X = -0.8f;
            droneDirection = 1f;
        }

        drone.Position = position;
        drone.Rotation = new Vector3(0f, drone.Rotation.Y + 100f * dt, 0f);
    }

    private void CollectCores(GameScriptContext context)
    {
        if (player is null)
            return;

        foreach (var core in cores)
        {
            if (!core.Visible || !context.OverlapsXZ(player, core, 0.15f))
                continue;

            core.Visible = false;
            collected++;
            context.Log($"Energy core collected: {collected}/{cores.Count}");
            UpdateWindowTitle(context);
        }
    }

    private void CheckDroneCollision(GameScriptContext context)
    {
        if (player is null || drone is null || hitCooldown > 0f)
            return;

        if (!context.OverlapsXZ(player, drone, 0.10f))
            return;

        lives--;
        hitCooldown = 1.25f;
        player.Position = spawnPosition;
        context.Log($"Drone hit! Lives remaining: {lives}");

        if (lives <= 0)
        {
            finished = true;
            context.SetWindowTitle("NEON CIRCUIT | SYSTEM FAILED | Close the game to retry");
        }
        else
        {
            UpdateWindowTitle(context);
        }
    }

    private void CheckExit(GameScriptContext context)
    {
        if (player is null || exitGate is null || !context.OverlapsXZ(player, exitGate, 0.1f))
            return;

        if (collected < cores.Count)
        {
            return;
        }

        finished = true;
        player.Color = new Vector4(0.25f, 1f, 0.45f, 1f);
        context.SetWindowTitle($"NEON CIRCUIT | SECTOR CLEARED | {collected}/{cores.Count} CORES");
        context.Log("SECTOR CLEARED! All energy cores recovered.");
    }

    private void UpdateWindowTitle(GameScriptContext context)
    {
        string exitState = collected >= cores.Count ? "EXIT OPEN" : $"CORES {collected}/{cores.Count}";
        context.SetWindowTitle($"NEON CIRCUIT | {exitState} | LIVES {lives} | WASD MOVE | SHIFT SPRINT");
    }
}
