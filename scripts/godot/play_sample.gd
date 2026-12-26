extends SceneTree
# Plays samples/HultUI.Samples.Godot as a player would, by Godot's own input, and says whether it did what it should:
#
#   godot --headless --path samples/HultUI.Samples.Godot --script <this file> -- [out=<folder for pictures, with a window>]
#
# "SAMPLE OK" and the exit code 0, or what went wrong. scripts/godot/try_package.py runs it on a game made with the package.

var out := ""
var wrong := 0
var leaving := false

func _initialize() -> void:
	for a in OS.get_cmdline_user_args():
		if a.begins_with("out="):
			out = a.substr(4)
	change_scene_to_file("res://Main.tscn")
	create_timer(60, true, false, true).timeout.connect(func():
		printerr("SAMPLE FAILED: not done after 60 s")
		quit(1))
	play()

# The game's own Quit ends it, and nothing else may.
func _finalize() -> void:
	if leaving and wrong == 0:
		print("SAMPLE OK")

func check(what: String, right: bool) -> void:
	print(("ok   " if right else "WRONG ") + what)
	if not right:
		wrong += 1

func wait(frames: int) -> void:
	for i in frames:
		await process_frame

func seconds(s: float) -> void:
	await create_timer(s, true, false, true).timeout

func picture(name: String) -> void:
	if out == "" or DisplayServer.get_name() == "headless":
		return
	# A dialog fades in, and the controls move to the graphics card some seconds after the start.
	await seconds(0.4)
	await RenderingServer.frame_post_draw
	root.get_texture().get_image().save_png(out.path_join(name + ".png"))

func key(code: Key, unicode := 0) -> void:
	for down in [true, false]:
		var e := InputEventKey.new()
		e.physical_keycode = code
		e.keycode = code
		e.pressed = down
		e.unicode = unicode if down else 0
		Input.parse_input_event(e)
		await wait(2)

func pad(button: JoyButton) -> void:
	for down in [true, false]:
		var e := InputEventJoypadButton.new()
		e.button_index = button
		e.pressed = down
		Input.parse_input_event(e)
		await wait(2)

func click(at: Vector2) -> void:
	for down in [true, false]:
		var e := InputEventMouseButton.new()
		e.button_index = MOUSE_BUTTON_LEFT
		e.position = at
		e.global_position = at
		e.pressed = down
		root.push_input(e, true)
		await wait(2)

func steer(to: Vector3) -> void:
	for a in ["move_left", "move_right", "move_up", "move_down"]:
		Input.action_release(a)
	if absf(to.x) > 0.2:
		Input.action_press("move_right" if to.x > 0 else "move_left")
	if absf(to.z) > 0.2:
		Input.action_press("move_down" if to.z > 0 else "move_up")

func coins() -> Array:
	return root.get_node("Main/Arena").get_children().filter(func(n): return n is Node3D and n.visible and n.get_node_or_null("Mesh") and n.get_node("Mesh").mesh is CylinderMesh)

func play() -> void:
	await wait(20)
	var ui: Control = root.get_node("Main/Layer/Ui")
	var ball: Node3D = root.get_node("Main/Arena/Ball")
	var in_menu := func() -> bool: return paused and root.gui_get_focus_owner() == ui
	var playing := func() -> bool: return not paused and root.gui_get_focus_owner() == null
	check("the game begins, with no menu", playing.call() and coins().size() == 12)
	await picture("play")

	await key(KEY_ESCAPE)
	check("Escape opens the menu, with the focus in it", in_menu.call())
	var stood := ball.position
	Input.action_press("move_left")
	await wait(10)
	Input.action_release("move_left")
	check("the ball stands still meanwhile", ball.position == stood)
	await picture("pause")
	await key(KEY_ESCAPE)
	check("Escape closes it, and the game does not open it again", playing.call())

	Input.action_press("move_right")
	await seconds(0.4)
	Input.action_release("move_right")
	check("the ball rolls", ball.position.x > 0.5)

	var size := root.get_visible_rect().size
	await click(size / 2)
	check("a click in the game is the game's", playing.call())
	await click(Vector2(size.x - 50, 36))
	check("a click on Menu opens it", paused)
	await key(KEY_ESCAPE)

	await pad(JOY_BUTTON_START)
	check("so does Start on a gamepad", in_menu.call())
	await pad(JOY_BUTTON_DPAD_DOWN)
	await pad(JOY_BUTTON_A)
	await picture("list")
	await pad(JOY_BUTTON_B)
	check("B closes the list that A opened, and not the menu", in_menu.call())
	await pad(JOY_BUTTON_B)
	check("the next B closes the menu", playing.call())

	Engine.time_scale = 4
	while not paused and coins().size() > 0:
		var nearest: Node3D = coins().reduce(func(a, b): return a if a.position.distance_to(ball.position) < b.position.distance_to(ball.position) else b)
		steer(nearest.position - ball.position)
		await process_frame
	steer(Vector3.ZERO)
	Engine.time_scale = 1
	await wait(5)
	check("with every coin fetched the round ends, and asks for the name", in_menu.call() and ui.get("IsTyping"))
	for letter in "Ada":
		await key(OS.find_keycode_from_string(letter.to_upper()), letter.unicode_at(0))
	await picture("name")
	await key(KEY_ENTER)
	check("Enter keeps the time", in_menu.call() and not ui.get("IsTyping"))
	await picture("best")
	await key(KEY_ENTER)
	check("and the next begins a new round", playing.call() and coins().size() == 12 and ball.position.length() < 1)

	# Quit is the last of the menu's five, and the second of the dialog's two.
	await pad(JOY_BUTTON_START)
	await picture("pause-best")
	await key(KEY_TAB)
	await key(KEY_TAB)
	await key(KEY_TAB)
	await key(KEY_TAB)
	await key(KEY_ENTER)
	await picture("quit")
	check("Quit asks first", in_menu.call())
	if wrong > 0:
		printerr("SAMPLE FAILED: %d wrong" % wrong)
		quit(1)
		return
	leaving = true
	await key(KEY_TAB)
	await key(KEY_ENTER)
	await seconds(2)
	leaving = false
	printerr("SAMPLE FAILED: the game did not quit")
	quit(1)
