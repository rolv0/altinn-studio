# Builds the images for this machine's architecture and smoke-tests them, as the workflow does on each architecture.

# The tag apps name: the major of the app libraries the images are for, then the .NET version they carry.
export LINE := 9-11.0

.PHONY: build test line

build:
	./build.sh

test:
	./test/smoke.sh

line:
	@echo $(LINE)
