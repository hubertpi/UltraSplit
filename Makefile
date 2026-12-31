UUID = ultrasplit@hubertpi
BUNDLE = $(UUID).shell-extension.zip

.PHONY: pack install test
pack:
	gnome-extensions pack --force --extra-source=geometry.js --extra-source=taskbar.js --extra-source=systemTray.js extension

install: pack
	gnome-extensions install $(BUNDLE)

test:
	gjs -m tests/geometry.js
