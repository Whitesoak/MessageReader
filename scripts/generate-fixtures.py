"""Developer-only independent oracle: pip install python-can cantools.
Runtime and installed app do not use Python or these packages.
"""
import sys
from pathlib import Path
root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / '.tools' / 'python-deps'))
import can
import cantools
import math
import json
import struct
import zlib

samples = root / 'samples'
samples.mkdir(exist_ok=True)
db = cantools.database.load_file(str(samples / 'demo.dbc'))
frames = []
oracle = []
for i in range(1201):
    t = i * .05
    values = {'PackVoltage': 48 + 2 * math.sin(t / 7), 'PackCurrent': 25 * math.sin(t / 3) - 6,
              'SOC': 90 - t * .25, 'Temperature': 27 + 5 * math.sin(t / 13),
              'State': 1 if i % 400 < 250 else 2, 'Counter': i % 256}
    payload = db.encode_message(256, values, strict=False)
    frames.append(can.Message(timestamp=t, arbitration_id=256, is_extended_id=False, data=payload, channel=0))
    oracle.append({'time': t, 'id': 256, 'values': db.decode_message(256, payload, decode_choices=False)})
    mode = i % 2
    values = {'Speed': 1500 + 1100 * math.sin(t / 8), 'Torque': 30 * math.sin(t / 4), 'Mode': mode,
              ('MotorTemp' if mode == 0 else 'InverterTemp'): 40 + 10 * math.sin(t / 15)}
    payload = db.encode_message(512, values, strict=False)
    frames.append(can.Message(timestamp=t + .002, arbitration_id=512, is_extended_id=False, data=payload, channel=0))
    oracle.append({'time': t + .002, 'id': 512, 'values': db.decode_message(512, payload, decode_choices=False)})
for ext, cls in [('asc', can.ASCWriter), ('blf', can.BLFWriter)]:
    with cls(str(samples / ('demo.' + ext))) as writer:
        for frame in frames: writer.on_message_received(frame)
(samples / 'oracle.json').write_text(json.dumps(oracle), encoding='utf-8')

# Additional formats produced by python-can, independent of the C# readers.
special = [can.Message(timestamp=0, arbitration_id=0x18FF0101, is_extended_id=True, data=bytes(range(8)),channel=1),
           can.Message(timestamp=.1, arbitration_id=0x123, is_extended_id=False,is_fd=True,data=bytes(range(64)),channel=0),
           can.Message(timestamp=.2, arbitration_id=0x321,is_extended_id=False,is_remote_frame=True,dlc=8,channel=0),
           can.Message(timestamp=.3, arbitration_id=0x123,is_extended_id=False,is_fd=True,data=bytes(range(12)),channel=2)]
for ext, cls in [('asc',can.ASCWriter), ('blf',can.BLFWriter)]:
    with cls(str(samples / ('formats.' + ext))) as writer:
        for frame in special:writer.on_message_received(frame)
with can.ASCWriter(str(samples / 'relative.asc'), timestamps_format='relative') as writer:
    for frame in frames[:6]: writer.on_message_received(frame)
with can.BLFWriter(str(samples / 'uncompressed.blf'), compression_level=0) as writer:
    for frame in special: writer.on_message_received(frame)
print('Generated independent fixtures:',len(frames),'frames; cantools',cantools.__version__,'python-can',can.__version__)

# Independent binary fixtures for V2 timestamps, CAN_MESSAGE2, FD64, and objects
# deliberately split across container boundaries. Validate with python-can too.
def obj(kind, payload, timestamp, version=1, flags=2):
    hs = 32 if version == 1 else 40
    header = struct.pack('<4sHHII', b'LOBJ', hs, version, hs + len(payload), kind)
    extra = struct.pack('<IHHQ', flags,0,0,timestamp) if version==1 else struct.pack('<IBxHQ8x',flags,0,0,timestamp)
    return header+extra+payload
classic = obj(86,struct.pack('<HBBI8s',2,1,8,0x80001234,b'abcdefgh')+bytes(8),12500,flags=1)
fd64 = obj(101,struct.pack('<BBBBIIIIIIIHBBI',3,9,12,0,0x321,0,0x1000,0,0,0,0,0,0,0,0)+bytes(range(12)),250000000,version=2)
unknown = obj(999,bytes(4),300000000)
blob = classic+fd64+unknown
chunks = [blob[:23],blob[23:71],blob[71:]]
containers=[]
for chunk in chunks:
    compressed=zlib.compress(chunk)
    body=struct.pack('<H6xI4x',2,len(chunk))+compressed
    size=16+len(body)
    containers.append(struct.pack('<4sHHII',b'LOBJ',16,1,size,10)+body+bytes(size%4))
with (samples/'demo.blf').open('rb') as stream:header=bytearray(stream.read(144))
struct.pack_into('<Q',header,16,144+sum(map(len,containers)))
struct.pack_into('<I',header,32,3)
(samples/'advanced.blf').write_bytes(header+b''.join(containers))
validated=list(can.BLFReader(str(samples/'advanced.blf')))
assert len(validated)==2 and validated[0].timestamp==.125 and validated[1].data==bytearray(range(12))
print('python-can validated cross-container / V2 / FD64 fixture')
