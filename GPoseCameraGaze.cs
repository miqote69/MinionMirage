using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Common.Math;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;

namespace MinionMirage;

internal sealed unsafe class GPoseCameraGaze
{
    // Native look-at groups "base" and "eyes", resolved against the current skeleton.
    private const int HeadGroup = 0;
    private const int EyeGroup = 1;
    private const float DefaultBlendTime = -1f;
    // The pause byte and position union are private fields in API 15.
    private const int PauseReasonsOffset = 0x24;
    private const int WorldPositionOffset = 0x10;

    private delegate void BindSkeleton(LookAtContainer* lookAt);
    private delegate int GetSkeletonChannelCount(CharacterBase* draw);
    private delegate int FindChannel(CharacterLookAtController* controller, int group);
    private delegate void SetWorldTarget(LookAtContainer* lookAt, Vector3* position, int channel, nint options, float blendTime);
    private delegate void ResetTarget(LookAtContainer* lookAt, int channel, float blendTime);

    private readonly BindSkeleton bindSkeleton;
    private readonly GetSkeletonChannelCount getSkeletonChannelCount;
    private readonly FindChannel findChannel;
    private readonly SetWorldTarget setWorldTarget;
    private readonly ResetTarget resetTarget;

    private Vector3? faceCameraPosition;
    private (nint Actor, uint Row, nint Draw) current;
    private WorldTarget? head;
    private WorldTarget? eyes;

    private GPoseCameraGaze(ISigScanner scanner)
    {
        // Character's draw-ready path binds the LookAt controller to the new skeleton.
        bindSkeleton = Resolve<BindSkeleton>(scanner,
            "E8 ?? ?? ?? ?? 48 8B 03 48 8B CB FF 50 10 83 F8 08 75 ?? 0F B7 83 8C 00 00 00 FF C8");
        getSkeletonChannelCount = Resolve<GetSkeletonChannelCount>(scanner,
            "E8 ?? ?? ?? ?? 41 89 86 64 0B 00 00 48 8D 3D ?? ?? ?? ?? 49 8D 9E 68 0B 00 00 BE 06 00 00 00");
        findChannel = Resolve<FindChannel>(scanner,
            "83 FA 06 7D ?? 48 63 C2 8B 84 81 68 0B 00 00 C3 B8 FF FF FF FF C3");
        setWorldTarget = Resolve<SetWorldTarget>(scanner,
            "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 60 F3 0F 10 02 48 8D 05 ?? ?? ?? ?? F3 0F 10 4A 04");
        resetTarget = Resolve<ResetTarget>(scanner,
            "48 89 5C 24 20 55 56 57 41 56 41 57 48 81 EC 80 00 00 00 0F 29 74 24 70 0F 29 7C 24 60 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 44 24 50 44 8B FA 48 8B E9");
    }

    internal static GPoseCameraGaze? Create(ISigScanner scanner, IPluginLog log)
    {
        try
        {
            return new GPoseCameraGaze(scanner);
        }
        catch (KeyNotFoundException exception)
        {
            log.Error(exception, "GPose minion gaze is unavailable on this client.");
            return null;
        }
    }

    internal void Update(Character* actor, bool appearanceReady)
    {
        var events = EventFramework.Instance();
        if (events == null)
            return;

        var pose = &events->EventSceneModule.EventGPoseController;
        var faceCamera = pose->IsFaceCameraEnabled();
        var trackCamera = pose->IsGazeCameraEnabled();
        var cameras = CameraManager.Instance();
        var camera = cameras == null ? null : cameras->GetActiveCamera();
        Vector3? cameraPosition = camera == null ? null : camera->SceneCamera.Position;
        faceCameraPosition = faceCamera ? faceCameraPosition ?? cameraPosition : null;

        if (actor == null)
        {
            ForgetActor();
            return;
        }

        var draw = actor->GetCharacterBase();
        var key = ((nint)actor, actor->BaseId, (nint)draw);
        if (key != current)
        {
            ForgetActor();
            current = key;
        }

        var lookAt = &actor->LookAt;
        if (!appearanceReady || !faceCamera)
            Release(lookAt, ref head);
        if (!appearanceReady || !(faceCamera || trackCamera))
            Release(lookAt, ref eyes);

        // Match the game's pause behavior and wait for a usable skeleton.
        if (!appearanceReady || !(faceCamera || trackCamera)
            || *((byte*)&actor->RepresentationContainer + PauseReasonsOffset) != 0
            || draw == null || draw->Skeleton == null)
            return;

        // A model can finish drawing before its look-at rig becomes available.
        if (lookAt->Controller.ParamCount <= 0 && actor->IsReadyToDraw() && getSkeletonChannelCount(draw) > 0)
            bindSkeleton(lookAt);

        if (faceCameraPosition is { } face)
            Aim(lookAt, HeadGroup, face, ref head);
        if ((trackCamera ? cameraPosition : faceCameraPosition) is { } eye)
            Aim(lookAt, EyeGroup, eye, ref eyes);
    }

    internal void End(Character* actor = null)
    {
        if (actor != null && current == ((nint)actor, actor->BaseId, (nint)actor->GetCharacterBase()))
        {
            Release(&actor->LookAt, ref head);
            Release(&actor->LookAt, ref eyes);
        }

        faceCameraPosition = null;
        ForgetActor();
    }

    private void Aim(LookAtContainer* lookAt, int group, Vector3 position, ref WorldTarget? owned)
    {
        var channel = findChannel(&lookAt->Controller, group);
        if (!HasChannel(lookAt, channel) || Matches(lookAt, channel, position))
            return;

        setWorldTarget(lookAt, &position, channel, 0, DefaultBlendTime);
        owned = new WorldTarget(channel, position);
    }

    private void Release(LookAtContainer* lookAt, ref WorldTarget? owned)
    {
        if (owned is { } target && HasChannel(lookAt, target.Channel) && Matches(lookAt, target.Channel, target.Position))
            resetTarget(lookAt, target.Channel, DefaultBlendTime);

        owned = null;
    }

    private static bool HasChannel(LookAtContainer* lookAt, int channel)
        => channel >= 0 && channel < lookAt->Controller.ParamCount && channel < lookAt->Controller.Params.Length;

    private static bool Matches(LookAtContainer* lookAt, int channel, Vector3 position)
    {
        var target = lookAt->Controller.Params[channel].TargetParam;
        return target.Type == CharacterLookAtTargetParam.TargetInfoType.Unk3
            && ((Vector3*)((byte*)&target + WorldPositionOffset))->Equals(position);
    }

    private void ForgetActor()
    {
        current = default;
        head = eyes = null;
    }

    private static T Resolve<T>(ISigScanner scanner, string signature) where T : Delegate
        => Marshal.GetDelegateForFunctionPointer<T>(scanner.ScanText(signature));

    private readonly record struct WorldTarget(int Channel, Vector3 Position);
}
