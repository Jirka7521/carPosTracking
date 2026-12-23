#include "bluetooth/BleBond.h"

#include "mbedtls/aes.h"

bool BleBond::resolves(const BluetoothAddress& seen) const {
  if (seen == address || (hasIdentity && seen == identity)) {
    return true;
  }
  if (!hasIdentity || (seen.bytes[0] >> 6) != 0x1) {
    return false;  // not a resolvable private address
  }

  // Core spec Vol 3 H 2.2.2: the lower half of the address must be the AES hash of
  // its upper half under the identity key. Bluedroid keeps the key least
  // significant byte first; AES wants the opposite.
  uint8_t key[kKeySize];
  for (std::size_t i = 0; i < kKeySize; ++i) {
    key[i] = identityKey[kKeySize - 1 - i];
  }
  uint8_t block[kKeySize] = {};
  block[13] = seen.bytes[0];
  block[14] = seen.bytes[1];
  block[15] = seen.bytes[2];
  uint8_t hash[kKeySize] = {};

  mbedtls_aes_context aes;
  mbedtls_aes_init(&aes);
  const bool ok =
      mbedtls_aes_setkey_enc(&aes, key, kKeySize * 8) == 0 &&
      mbedtls_aes_crypt_ecb(&aes, MBEDTLS_AES_ENCRYPT, block, hash) == 0;
  mbedtls_aes_free(&aes);

  return ok && hash[13] == seen.bytes[3] && hash[14] == seen.bytes[4] &&
         hash[15] == seen.bytes[5];
}
