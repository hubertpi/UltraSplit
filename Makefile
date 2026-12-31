UUID = ultrasplit@hubertpi
BUNDLE = $(UUID).shell-extension.zip

.PHONY: pack install test
pack:
	gnome-extensions pack --force --extra-source=geometry.js --extra-source=taskbar.js --extra-source=systemTray.js --extra-source=placements.js --extra-source=fullscreen.js --extra-source=session.js --extra-source=restoreQueue.js --extra-source=layouts.js --extra-source=snap.js extension

install: pack
	gnome-extensions install $(BUNDLE)

test:
	gjs -m tests/geometry.js
	gjs -m tests/placements.js
	gjs -m tests/fullscreen.js
	gjs -m tests/restoreQueue.js
	gjs -m tests/layouts.js
