# Which way back from a driver restart works

On 2027-01-02 the graphics driver of a PC with an RTX 4080 (Windows 11, driver 610.88) was restarted
for real, with twelve HultUI windows open. None of them came back: ten never returned from a call into
the driver and two crashed while the lost objects were destroyed or new ones made. Every simulated loss
had come back before that.

A restart makes the screen black for whoever sits at the PC, so this tries every way back at once. Each
is a process of its own with one small window (`Variants.cs` lists them): destroy the lost context at once, wait until the
driver says that the reset is over, wait without a call, leave the old objects alone, a new window, the
other API, or drawing on the CPU and never calling the driver again.

```
DriverReset --out=DIR --seconds=60                  # all of them; restart the driver after "all ready"
DriverReset --out=DIR --seconds=15 --simulate=5     # a played loss, to see that the tool itself works
DriverReset --out=DIR --seconds=15 --only=stuck     # Windows: what it writes about a window that hangs
```

It does not restart the driver itself. `dxcap -forcetdr` does, from an elevated prompt: **save your work
first, other programs lose their graphics too**.

In `DIR`: `report.txt` sums up; `<variant>.log` has every call before it is made and after; for a window
that did not return from a call for four seconds, `<variant>.stacks.txt` has the stacks of its threads
and the text of its windows; a process that crashed leaves `<variant>.dmp`; `watcher.log` says when Direct3D lost its device and could make a new one.

What is known without a restart: NVIDIA's OpenGL and Vulkan are one file, `nvoglv64.dll`, which stays in
the process after everything of both is destroyed. In a window that had a Vulkan swapchain, what the CPU
draws into the window does not show.
