# Pico 2 GPIO firmware, protocol v2 (MicroPython).
# One command per line on USB serial, one reply line per command.
#
# Backward compatible with v1 replies, plus:
#   VERSION                 -> "VERSION 2"
#   READ_IN_<pin>           -> "value pin_in_<pin>: <0|1>"  (pull-down read, never drives the pin, no delay)
#   PULSE_<pin>_<ms>        -> "OK_PULSE_<pin>"              (high now, low after <ms>, timed on the Pico:
#                                                             the relay is released even if the PC crashes)
# Changes from v1:
#   - no "RECU:" echo and no "DEBUG" line: exactly one reply per command;
#   - GET_VALUE_IN_<pin> no longer drives the pin low for 1 s before reading (that could short an
#     input driven high by the machine, and blocked the Pico for a second); it now behaves like READ_IN.

from machine import Pin, Timer
import machine
import sys

VERSION = 2
MAX_PULSE_MS = 60 * 60 * 1000   # safety cap: 1 hour
_timers = {}


def _out(pin):
    return Pin("GP" + str(pin), Pin.OUT)


def _release(pin):
    def cb(_t):
        _out(pin).value(0)
        _timers.pop(pin, None)
    return cb


def pulse(pin, ms):
    ms = max(1, min(int(ms), MAX_PULSE_MS))
    old = _timers.pop(pin, None)
    if old:
        old.deinit()
    _out(pin).value(1)
    t = Timer(-1)
    t.init(mode=Timer.ONE_SHOT, period=ms, callback=_release(pin))
    _timers[pin] = t


def read_in(pin):
    return Pin("GP" + str(pin), Pin.IN, Pin.PULL_DOWN).value()


def handle(cmd):
    if cmd == "VERSION":
        return "VERSION " + str(VERSION)
    if cmd == "LED_ON":
        Pin("LED", Pin.OUT).on()
        return "OK_LED_ON"
    if cmd == "LED_OFF":
        Pin("LED", Pin.OUT).off()
        return "OK_LED_OFF"
    if cmd.startswith("SET_LOW_"):
        pin = int(cmd[8:])
        t = _timers.pop(pin, None)
        if t:
            t.deinit()
        _out(pin).value(0)
        return "OK_" + repr(cmd)
    if cmd.startswith("SET_HIGH_"):
        _out(int(cmd[9:])).value(1)
        return "OK_" + repr(cmd)
    if cmd.startswith("PULSE_"):
        pin, ms = cmd[6:].split("_")
        pulse(int(pin), int(ms))
        return "OK_PULSE_" + pin
    if cmd.startswith("READ_IN_") or cmd.startswith("GET_VALUE_IN_"):
        pin = cmd.split("_")[-1]
        return "value pin_in_" + pin + ": " + str(read_in(int(pin)))
    if cmd.startswith("GET_VALUE_OUT_"):
        pin = cmd[14:]
        return "value pin_out_" + pin + ": " + str(_out(int(pin)).value())
    if cmd == "REBOOT":
        print("soft reset...")
        machine.reset()
    return "Unknown command"


while True:
    line = sys.stdin.readline()
    if not line:
        continue
    cmd = line.strip()
    if not cmd:
        continue
    try:
        print(handle(cmd))
    except Exception as e:  # bad pin number, malformed command...
        print("ERR " + str(e))
