# Independent reference encoder for trigun-sim/1, written from docs/formats/trigun-sim-v1.md
# (not from the C# code), so the fixtures cross-check the decoder.
# Run: python3 make_trigun_sim_fixtures.py ../trigun-sim-v1
import struct, json, os, sys
out = sys.argv[1]

def crc16(data):
    crc = 0xFFFF
    for b in data:
        crc ^= b << 8
        for _ in range(8):
            crc = ((crc << 1) ^ 0x1021) & 0xFFFF if crc & 0x8000 else (crc << 1) & 0xFFFF
    return crc

def frame(msg_type, seq, payload, version=1, length=None):
    length = len(payload) if length is None else length
    body = bytes([version, msg_type]) + struct.pack('<HB', seq, length) + payload
    return b'\xA5\x5A' + body + struct.pack('<H', crc16(body))

T = 1796378400000  # 2026-12-04T10:00:00Z in Unix ms
def prefix(sysid=7, t=T): return struct.pack('<Bq', sysid, t)

cases = {}
cases['heartbeat'] = (frame(1, 1, prefix()), [{"kind": "sample", "sequence": 1, "sourceId": "7", "heartbeat": True, "sourceTimeMs": T}])
cases['position'] = (frame(2, 2, prefix() + struct.pack('<iiii', 129716000, 775946000, 920500, 45250)),
    [{"kind": "sample", "sequence": 2, "latitude": 12.9716, "longitude": 77.5946, "altitudeMsl": 920.5, "altitudeRelative": 45.25}])
cases['position_negative'] = (frame(2, 3, prefix() + struct.pack('<iiii', -338688000, -704000000, -12000, 0)),
    [{"kind": "sample", "sequence": 3, "latitude": -33.8688, "longitude": -70.4, "altitudeMsl": -12.0, "altitudeRelative": 0.0}])
cases['motion'] = (frame(3, 4, prefix() + struct.pack('<HHhh', 1234, 27050, -1520, 375)),
    [{"kind": "sample", "sequence": 4, "groundSpeed": 12.34, "heading": 270.5, "roll": -15.2, "pitch": 3.75}])
cases['battery'] = (frame(4, 5, prefix() + struct.pack('<HB', 15800, 87)),
    [{"kind": "sample", "sequence": 5, "batteryVoltage": 15.8, "batteryRemaining": 87.0}])
cases['missing_values'] = (frame(3, 6, prefix() + struct.pack('<HHhh', 0xFFFF, 0xFFFF, -32768, -32768)) + frame(4, 7, prefix() + struct.pack('<HB', 0xFFFF, 0xFF)),
    [{"kind": "sample", "sequence": 6, "allMissing": True}, {"kind": "sample", "sequence": 7, "allMissing": True}])
cases['sequence_wraps'] = (frame(1, 65535, prefix()) + frame(1, 0, prefix()), [{"kind": "sample", "sequence": 65535}, {"kind": "sample", "sequence": 0}])
good = frame(1, 8, prefix())
bad_crc = bytearray(good); bad_crc[-1] ^= 0x01
# After a bad checksum only the sync bytes are skipped (the length may be the corrupt part), so the
# rest of the broken frame is then skipped as noise.
cases['bad_checksum_then_good'] = (bytes(bad_crc) + good, [{"kind": "problem", "problem": "BadChecksum"}, {"kind": "problem", "problem": "SkippedBytes"}, {"kind": "sample", "sequence": 8}])
cases['noise_then_good'] = (bytes([0x00, 0xFF, 0xA5, 0x00, 0x13]) + good, [{"kind": "problem", "problem": "SkippedBytes"}, {"kind": "problem", "problem": "SkippedBytes"}, {"kind": "sample", "sequence": 8}])
cases['oversized_length'] = (b'\xA5\x5A' + bytes([1, 1]) + struct.pack('<HB', 9, 65) + good, [{"kind": "problem", "problem": "Oversized"}, {"kind": "problem", "problem": "SkippedBytes"}, {"kind": "sample", "sequence": 8}])
cases['unknown_type'] = (frame(0x7F, 10, prefix()) + good, [{"kind": "problem", "problem": "UnsupportedMessage"}, {"kind": "sample", "sequence": 8}])
cases['unsupported_version'] = (frame(1, 11, prefix(), version=2) + good, [{"kind": "problem", "problem": "UnsupportedVersion"}, {"kind": "sample", "sequence": 8}])
cases['short_payload'] = (frame(2, 12, prefix()) + good, [{"kind": "problem", "problem": "Malformed"}, {"kind": "sample", "sequence": 8}])
cases['negative_time'] = (frame(1, 13, struct.pack('<Bq', 7, -5)), [{"kind": "problem", "problem": "Malformed"}])
cases['out_of_range_values'] = (frame(2, 14, prefix() + struct.pack('<iiii', 2000000000, 0, 0, 0)) + frame(3, 15, prefix() + struct.pack('<HHhh', 100, 65000, 0, 0)),
    [{"kind": "sample", "sequence": 14, "latitude": 200.0, "invalid": ["Position"]}, {"kind": "sample", "sequence": 15, "heading": 650.0, "invalid": ["Heading"]}])

os.makedirs(out, exist_ok=True)
for name, (data, expected) in cases.items():
    with open(os.path.join(out, name + '.hex'), 'w') as f:
        f.write(data.hex(' ') + '\n')
    with open(os.path.join(out, name + '.expected.json'), 'w') as f:
        json.dump(expected, f, indent=2); f.write('\n')
print(len(cases), 'fixtures')
