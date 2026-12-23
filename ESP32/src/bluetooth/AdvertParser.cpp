#include "bluetooth/AdvertParser.h"

#include <cstring>

namespace {

// Data types from the Bluetooth SIG's "Assigned Numbers", section 2.3.
constexpr uint8_t kServices16Partial  = 0x02;
constexpr uint8_t kServices16Complete = 0x03;
constexpr uint8_t kShortName          = 0x08;
constexpr uint8_t kCompleteName       = 0x09;
constexpr uint8_t kServiceData16      = 0x16;
constexpr uint8_t kAppearance         = 0x19;

// 16-bit service ids that only item finders use: Samsung SmartTag (two
// generations) and Tile.
bool isTagService(uint16_t uuid) {
  return uuid == 0xFD5A || uuid == 0xFD59 || uuid == 0xFEED || uuid == 0xFEEC;
}

uint16_t readLe16(const uint8_t* data) {
  return static_cast<uint16_t>(data[0] | (data[1] << 8));
}

// Length of the valid UTF-8 character at `text`, or 0 when it is not one.
std::size_t characterLength(const uint8_t* text, std::size_t left) {
  const uint8_t lead = text[0];
  std::size_t   size = 0;
  uint32_t      min  = 0;
  uint32_t      code = 0;
  if (lead < 0x80) {
    return 1;
  } else if ((lead & 0xE0) == 0xC0) {
    size = 2; min = 0x80;    code = lead & 0x1F;
  } else if ((lead & 0xF0) == 0xE0) {
    size = 3; min = 0x800;   code = lead & 0x0F;
  } else if ((lead & 0xF8) == 0xF0) {
    size = 4; min = 0x10000; code = lead & 0x07;
  } else {
    return 0;
  }
  if (size > left) {
    return 0;
  }
  for (std::size_t i = 1; i < size; ++i) {
    if ((text[i] & 0xC0) != 0x80) {
      return 0;
    }
    code = (code << 6) | (text[i] & 0x3F);
  }
  const bool surrogate = code >= 0xD800 && code <= 0xDFFF;
  return (code < min || code > 0x10FFFF || surrogate) ? 0 : size;
}

}  // namespace

void AdvertParser::parse(const uint8_t* data, std::size_t length,
                         BluetoothEvent& event) {
  bool haveCompleteName = false;

  // Each field: one length byte (covering type and value), the type, the value.
  std::size_t at = 0;
  while (at + 1 < length) {
    const std::size_t fieldLength = data[at];
    if (fieldLength == 0 || at + 1 + fieldLength > length) {
      break;  // padding, or a field that runs past the end
    }
    const uint8_t     type  = data[at + 1];
    const uint8_t*    value = data + at + 2;
    const std::size_t size  = fieldLength - 1;

    switch (type) {
      case kCompleteName:
        copyName(value, size, event);
        haveCompleteName = true;
        break;
      case kShortName:
        if (!haveCompleteName) {
          copyName(value, size, event);
        }
        break;
      case kAppearance:
        if (size >= 2) {
          event.category = fromAppearance(readLe16(value));
        }
        break;
      case kServices16Partial:
      case kServices16Complete:
        for (std::size_t i = 0; i + 1 < size; i += 2) {
          event.isTag = event.isTag || isTagService(readLe16(value + i));
        }
        break;
      case kServiceData16:
        event.isTag = event.isTag || (size >= 2 && isTagService(readLe16(value)));
        break;
      default:
        break;
    }
    at += 1 + fieldLength;
  }

  if (event.isTag) {
    event.category = DeviceCategory::Tag;
  }
}

DeviceCategory AdvertParser::fromClassOfDevice(uint32_t classOfDevice) {
  const uint32_t major = (classOfDevice >> 8) & 0x1F;
  const uint32_t minor = (classOfDevice >> 2) & 0x3F;
  switch (major) {
    case 1:
      return DeviceCategory::Computer;
    case 2:
      return DeviceCategory::Phone;
    case 4:
      return DeviceCategory::Audio;
    case 7:  // wearable; minor 1 is a wrist watch
      return minor == 1 ? DeviceCategory::Watch : DeviceCategory::Other;
    default:
      return DeviceCategory::Other;
  }
}

DeviceCategory AdvertParser::fromAppearance(uint16_t appearance) {
  switch (appearance >> 6) {  // the category; the low 6 bits are a subtype
    case 0x01:
      return DeviceCategory::Phone;
    case 0x02:
      return DeviceCategory::Computer;
    case 0x03:
      return DeviceCategory::Watch;
    case 0x08:
      return DeviceCategory::Tag;
    case 0x21:  // audio sink
    case 0x25:  // wearable audio device
      return DeviceCategory::Audio;
    default:
      return DeviceCategory::Other;
  }
}

void AdvertParser::copyName(const uint8_t* name, std::size_t length,
                            BluetoothEvent& event) {
  std::size_t written = 0;
  std::size_t at      = 0;
  while (at < length && name[at] != '\0') {
    std::size_t size = characterLength(name + at, length - at);
    const bool  bad  = size == 0;
    if (bad) {
      size = 1;
    }
    if (written + size >= BluetoothEvent::kNameSize) {
      break;  // no room for a whole character and the terminator
    }
    if (bad) {
      event.name[written] = '?';
    } else {
      memcpy(event.name + written, name + at, size);
    }
    written += size;
    at += size;
  }
  event.name[written] = '\0';
}
