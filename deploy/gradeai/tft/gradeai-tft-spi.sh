#!/bin/bash
# Reserve the Raspberry Pi 3B+ SPI0 pins for the TFT's software SPI.
set -euo pipefail
controller=/sys/devices/platform/soc/3f204000.spi
driver=/sys/bus/platform/drivers/spi-bcm2835
run_dir=/run/gradeai-tft-spi
marker=$run_dir/restore

fail() { echo "GradeAI TFT: $*" >&2; exit 1; }

case "${1:-}" in
    prepare)
        install -d -m 0700 "$run_dir"
        [[ ! -e "$marker" ]] || fail "SPI0 is already reserved"
        [[ "$(readlink -e /sys/class/spi_master/spi0/device)" == "$controller" ]] || fail "Unknown SPI0 controller"
        [[ "$(readlink -e "$controller/driver")" == "$driver" ]] || fail "Unknown SPI0 driver"
        for device in /sys/class/spi_master/spi0/spi0.*; do
            case "${device##*/}" in
                spi0.0|spi0.1) ;;
                *) fail "Unexpected device on SPI0: $device" ;;
            esac
        done
        [[ -c /dev/spidev0.0 && -c /dev/spidev0.1 ]] || fail "Expected SPI0 device nodes are unavailable"
        command -v fuser >/dev/null || fail "fuser is required to check SPI0 is idle"
        if owners=$(fuser /dev/spidev0.0 /dev/spidev0.1 2>&1) || [[ -n "$owners" ]]; then
            fail "SPI0 devices are in use or could not be checked: $owners"
        fi
        touch "$marker"
        printf '%s\n' "${controller##*/}" > "$driver/unbind"
        [[ ! -L "$controller/driver" ]] || fail "SPI0 did not release its pins"
        ;;
    restore)
        [[ -f "$marker" ]] || exit 0
        if [[ ! -L "$controller/driver" ]]; then
            printf '%s\n' "${controller##*/}" > "$driver/bind"
        fi
        [[ "$(readlink -e "$controller/driver")" == "$driver" ]] || fail "SPI0 was not restored"
        rm -f -- "$marker"
        ;;
    *) fail "Expected prepare or restore" ;;
esac
