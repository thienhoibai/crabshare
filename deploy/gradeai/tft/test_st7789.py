"""Thử màn ST7789 240 × 240 bằng SPI mềm trên Raspberry Pi 3B+."""

import argparse
from struct import pack
from time import sleep


# Số chân vật lý -> BCM. Bỏ các chân GradeAI đang dùng, kể cả chân 19.
PINS = {7: 4, 12: 18, 18: 24, 21: 9, 22: 25, 23: 11, 24: 8,
        26: 7, 36: 16, 37: 26, 38: 20, 40: 21}


class Display:
    def __init__(self, gpio, handle, pins, send_bytes=None):
        self.gpio = gpio
        self.handle = handle
        self.send_bytes = send_bytes
        self.sda, self.scl, self.cs, self.dc, self.rst = pins
        for pin, initial in zip(pins, (0, 0, 1, 0, 1)):
            gpio.gpio_claim_output(handle, pin, initial)

    def write(self, pin, value):
        self.gpio.gpio_write(self.handle, pin, value)

    def send(self, data):
        if self.send_bytes is not None:
            self.send_bytes(data)
            return
        write = self.gpio.gpio_write
        handle, sda, scl = self.handle, self.sda, self.scl
        for byte in data:
            for shift in range(7, -1, -1):
                write(handle, sda, (byte >> shift) & 1)
                write(handle, scl, 1)
                write(handle, scl, 0)

    def command(self, command, data=b""):
        self.write(self.cs, 0)
        try:
            self.write(self.dc, 0)
            self.send(bytes([command]))
            if data:
                self.write(self.dc, 1)
                self.send(data)
        finally:
            self.write(self.cs, 1)

    def initialize(self):
        self.write(self.rst, 0)
        sleep(0.025)
        self.write(self.rst, 1)
        sleep(0.150)
        self.command(0x01)  # Software reset
        sleep(0.150)
        self.command(0x11)  # Sleep out
        sleep(0.150)
        self.command(0x36, b"\x00")  # MADCTL
        self.command(0x3A, b"\x55")  # RGB565
        self.command(0x21)  # Inversion on for this IPS panel
        self.command(0x13)  # Normal display mode
        self.command(0x29)  # Display on
        sleep(0.025)

    def band(self, top, height, colour):
        self.command(0x2A, pack(">HH", 0, 239))
        self.command(0x2B, pack(">HH", top, top + height - 1))
        self.command(0x2C, pack(">H", colour) * (240 * height))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("sda", "scl", "cs", "dc", "rst"):
        parser.add_argument(f"--{name}", type=int, choices=sorted(PINS), required=True,
                            help="Số chân vật lý trên đầu cắm 40 chân")
    args = parser.parse_args()
    physical = (args.sda, args.scl, args.cs, args.dc, args.rst)
    if len(set(physical)) != len(physical):
        parser.error("Mỗi dây tín hiệu cần một chân riêng.")

    try:
        import lgpio
    except ImportError:
        parser.exit(1, "Chưa có lgpio. Trên Raspberry Pi OS, cài python3-lgpio và chạy bằng /usr/bin/python3.\n")

    handle = lgpio.gpiochip_open(0)
    try:
        display = Display(lgpio, handle, [PINS[pin] for pin in physical])
        display.initialize()
        print("Đang vẽ ba dải màu, vui lòng chờ…", flush=True)
        for index, rgb565 in enumerate((0xF800, 0x07E0, 0x001F)):
            display.band(index * 80, 80, rgb565)
        print("Đã gửi ảnh thử. Kiểm tra màn có ba dải màu đỏ, lục và lam.", flush=True)
    finally:
        lgpio.gpiochip_close(handle)


if __name__ == "__main__":
    main()
