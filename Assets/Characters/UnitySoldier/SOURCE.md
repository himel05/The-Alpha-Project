# Unity Soldier sample model

`Soldier.fbx` and `HumanoidIdle.anim` come from the installed Unity package `com.unity.render-pipelines.core` version 17.6.0, sample `RendererShaderUserValue_Common`.

The Soldier model is temporary third-person character art. The package's Unity Companion License is copied to `LICENSE.md` in this folder. The prototype applies its own URP material to the model.

Idle, walk, run, and jump animations are from [Human Basic Motions FREE](https://assetstore.unity.com/packages/3d/animations/human-basic-motions-free-154271) by Kevin Iglesias, version 2.4.2, imported into `Assets/Kevin Iglesias/Human Animations` under the Standard Unity Asset Store EULA. `BuildSoldierAnimations.cs` retargets the male humanoid clips to the Soldier avatar and creates `SoldierLocomotion.controller`.
