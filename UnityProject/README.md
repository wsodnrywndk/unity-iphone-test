# Ice Lab — Unity 6.3 test scene

Original small Unity 6.3 LTS C# project to validate Web builds on iPhone Safari.
Open with 6000.3.25f1, Web Build Support, build target Web. No third-party assets or music. Swipe/tap on ice to shoot; RESET PUCK resets the puck. Score detection uses the actual goal-line crossing. This is a rendering/input/physics test, not the full Ice Faceoff simulation.

Build: use the enabled IceLab scene with Web platform (Unity 6). Select a WebGL2-compatible renderer; avoid forcing WebGPU. Serve the resulting entire Web folder over HTTPS with correct MIME and compression headers. No IPA required.

Not yet compiled or tested in the Unity Editor.
