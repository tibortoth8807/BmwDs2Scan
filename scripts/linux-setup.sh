#!/usr/bin/env sh
# One-time setup on Linux Mint / Ubuntu for the "BMW Scanner 1.4" (PA Soft style) USB box and other FTDI K-line cables.
#
# The box has an FTDI USB-serial chip with its own USB ID (0333:0137), which the kernel's ftdi_sio driver does not
# know, so no /dev/ttyUSB0 appears. This adds a udev rule that tells ftdi_sio about the ID whenever the box is
# plugged in, and adds you to the 'dialout' group so programs may open serial ports.
set -e
RULE=/etc/udev/rules.d/99-bmw-kline.rules
sudo tee "$RULE" > /dev/null <<'RULES'
# BMW Scanner 1.4 / PA Soft compatible K-line box (FTDI chip with a custom USB ID)
ACTION=="add", SUBSYSTEM=="usb", ATTRS{idVendor}=="0333", ATTRS{idProduct}=="0137", RUN+="/sbin/modprobe ftdi_sio", RUN+="/bin/sh -c 'echo 0333 0137 > /sys/bus/usb-serial/drivers/ftdi_sio/new_id'"
# serial ports of FTDI-based K-line adapters readable by the dialout group
SUBSYSTEM=="tty", ATTRS{idVendor}=="0333", ATTRS{idProduct}=="0137", MODE="0660", GROUP="dialout", SYMLINK+="bmw-kline"
SUBSYSTEM=="tty", ATTRS{idVendor}=="0403", ATTRS{idProduct}=="6001", MODE="0660", GROUP="dialout"
RULES
sudo udevadm control --reload-rules
sudo usermod -aG dialout "$USER"
echo "Done. Unplug and replug the adapter; it appears as /dev/ttyUSB0 (and /dev/bmw-kline for the BMW Scanner box)."
echo "Log out and back in once so the 'dialout' group takes effect."
