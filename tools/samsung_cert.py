#!/usr/bin/env python3
"""Samsung TV signing certificates for Tizen developer mode: author + distributor, privilege level "Public".

Writes author.p12, distributor.p12 and signing.env (AuthorPass=..., DistributorPass=...) for scripts/deploy.sh.
It talks to the same online CA as Samsung's "Samsung Certificate Extension" for Tizen Studio (2.0.75, Oct 2025),
without Tizen Studio; python3 stdlib and the openssl CLI only.

  1. RSA-2048 keys and SHA-512 CSRs are made locally with openssl; the keys never leave this Mac.
  2. Samsung account login in the browser on THIS Mac: open the printed URL; Samsung's page POSTs the token
     (form field "code" = URL-encoded JSON) to http://localhost:4794/signin/callback, served here on loopback only.
  3. POST https://svdca.samsungqbe.com/apis/v3/authors      -> author certificate (PEM)
     POST https://svdca.samsungqbe.com/apis/v1/distributors -> device-profile.xml (the official client makes it too)
     POST https://svdca.samsungqbe.com/apis/v3/distributors -> distributor certificate (PEM) with the TVs' DUIDs
  4. PKCS#12 = key + [leaf, Samsung VD CA], PBE-SHA1-3DES and a SHA-1 MAC (what Tizen's BouncyCastle signer reads).

Protocol sources (read 2026-11-21):
  - Samsung/tizen-agent-skills (Apache-2.0), tizen-sdk-skills/common/lib/core/samsung-auth.js (login URL, callback),
    samsung-api.js (endpoints, form fields), samsung-cert.js (CSR, SAN, PKCS#12 flags), assets/samsung-tv-ca/*.
  - gifflet/tizen-cert-cli docs/SAMSUNG-CERT-API-SPEC.md (decompiled tizen-certificate-extension_2.0.75: fixed port
    4794, POST callback, CN=TizenSDK + e-mail in the distributor CSR, platform=VD on both distributor calls).
  - Apps2Samsung/Apps2Samsung Apps2Samsung.Core/Certificate/TizenCertificateService.cs, Samsung/SamsungOAuth.cs,
    Apps2Samsung.Cli/BrowserSamsungLogin.cs (dual-stack loopback listener); reisxd/tizen.js samsungCertificateCreator.js.

Usage:
  python3 -I tools/samsung_cert.py --duids-file frame.txt --duids-file q60r.txt --out ~/.config/navi-tizen
  python3 -I tools/samsung_cert.py --distributor-only --duids-file ... --out ...  # add a TV, keep the author cert
  python3 -I tools/samsung_cert.py --selftest DIR   # offline run: fake CA and fake login, same code otherwise
                                                   # (the fake CA needs OpenSSL 3; the real run also works with
                                                   # macOS's own LibreSSL)

Never prints tokens, passwords, keys, the account e-mail or whole DUIDs (only their first 4 characters and length).
"""

import argparse
import base64
import datetime
import hashlib
import http.server
import json
import os
import queue
import re
import secrets
import shutil
import signal
import socket
import ssl
import string
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

LOGIN_BASE = "https://account.samsung.com/mobile/account/check.do"
SERVICE_ID = "v285zxnl3h"  # Samsung Certificate Extension's client id since 2024-11
CALLBACK_PATH = "/signin/callback"
DEFAULT_PORT = 4794  # hard-coded in the official extension
CA_BASE = "https://svdca.samsungqbe.com"
AUTHOR_URL = CA_BASE + "/apis/v3/authors"
DISTRIBUTOR_V1_URL = CA_BASE + "/apis/v1/distributors"
DISTRIBUTOR_V3_URL = CA_BASE + "/apis/v3/distributors"
PRIVILEGE = "Public"
MAX_DUIDS = 50
P12_NAME = "UserCertificate"  # alias Samsung's own ProfileCrypto uses

# Samsung's TV CA certificates (public). The 2025 ones are what the current extension and Samsung/tizen-agent-skills
# ship; the 2014/2015 ones are the previous generation (same distributor CA name, other key). The leaf's signature
# decides which one goes into the .p12.
CA_CERTS = [
    ("Samsung VD Author CA (2025)", "50:79:19:6A:1C:32:87:2A:8B:CE:74:52:3F:C1:2A:D3:55:7E:2D:87:C5:6F:AF:BA:7C:6D:09:DC:ED:13:B7:10", """
MIIEfzCCA2egAwIBAgIEaFN6QzANBgkqhkiG9w0BAQ0FADBeMRowGAYDVQQKDBFUaXplbiBBc3NvY2lhdGlvbjEaMBgGA1UECwwRVGl6ZW4gQXNz
b2NpYXRpb24xJDAiBgNVBAMMG1RpemVuIERldmVsb3BlcnMgUm9vdCBDbGFzczAeFw0yNTA2MTkwNDI2MzhaFw00MDA2MTkwNDI2MzhaMIGSMQsw
CQYDVQQGEwJLUjEaMBgGA1UECAwRUmVwdWJsaWMgb2YgS29yZWExEzARBgNVBAcMClN1d29uIENpdHkxJjAkBgNVBAoMHVNhbXN1bmcgRWxlY3Ry
b25pY3MgQ28uLCBMdGQuMQswCQYDVQQLDAJWRDEdMBsGA1UEAwwUU2Ftc3VuZyBWRCBBdXRob3IgQ0EwggIiMA0GCSqGSIb3DQEBAQUAA4ICDwAw
ggIKAoICAQCNLJUDeRdCsRgFNc0VW3Jwx1V/H9EcNmuA0RwLqyJyurv0pRyClBShiPBBnJP+rt91k9zhqpTp5r/8xUnIWyyuCd7PassOp4po3ZiL
v/0yFclSjIpYIOHYyIHZkamCm6+L5fSmOzXnzwRId/1rb2LKuz9AP3Hk9I0TSYxlSFbz0jkbAxvcGgrZA6siohXUwKRxWfhZTpPQsWd9ZtNRQmg6
XYouK9h06TxJ8mYHIpvaDwfnxFPtYdAjljCAjUr/UdNPKnC13JCWTCDQXK5ZPSbLxQZD5tDbZSw7kjXFGIHts8bQDN2knMqal1dzZjpa5pvrRiWe
img59duMMKzs8l96Hap+13ND6+sN+0gvFc4JuzBUoqRaQqW/WHl7d1+ySC0z2KUhc4bRUK28rT8fWJ0YkDpxjTvxuM6qdaDnraPnJO6Cze1MoD7y
CDcLkWUmMOv8yxD1cpZcWN7ZMlUzKt73TqHce9zxkvo5QB3VsXPC8H5LP32vRB03XBhqL6yDDejioyEtpgn3WOdkHz6sJqTvoKe8fSoEa+S6SXct
sVBI5RMToq9q20rNjCSVGur56WVc8jkXuc3RSxgFzMx3RVunfy12hQnbFTWPwfPFS+YO/eHC2w6O9nB9sm7lHsm+PPc5Nrxty7AS/qVvwLPlkgDw
PF7U4LT90ycz+wYHC8LIRwIDAQABoxAwDjAMBgNVHRMEBTADAQH/MA0GCSqGSIb3DQEBDQUAA4IBAQBNSFmmWl9AjcxAyNWQBlO8/Wrc70MlB2Jp
Z55Vuw2e8rQvWmBC5SjNRHmIu57HgMMGuj0oudCjH/fUkIIk4XC8DMAj82wUMPKHaihDzylEtj4Otti1SNNjdCIvVPJg3FzcqWR/8xxrYrfoAWsS
2eTTFpx2Ogc3n4XevbwfDPQiWZhE88cbuzWcHIBbwRVU4kjEdFXcsuj6hLijMXkd/BFgtUOhpo+5H3OnLKdl9yjovOP9A4H3/Ip1ptM7QskVNjLd
gJ8wSzZvFSVrYL7Oft82Jy86eKrQ9kDg46qaDbBfUzRs8akbSfImsskYO97EB+GXbtx92EBhBSHFKe/GAM0p
"""),
    ("VD DEVELOPER Public CA Class (2025)", "BF:18:85:9E:B0:24:CC:1D:63:F0:08:DC:DD:D6:43:07:7B:0D:E5:3E:95:8F:35:99:3F:F0:08:8D:1A:1D:31:AE", """
MIIEvDCCA6SgAwIBAgIQEFcJZvLWjnZy2s9RsDWhmTANBgkqhkiG9w0BAQ0FADCBkTELMAkGA1UEBhMCS1IxFDASBgNVBAgMC1NvdXRoIEtvcmVh
MQ4wDAYDVQQHDAVTdXdvbjEmMCQGA1UECgwdU2Ftc3VuZyBFbGVjdHJvbmljcyBDby4sIEx0ZC4xCzAJBgNVBAsMAlZEMScwJQYDVQQDDB5WRCBE
RVZFTE9QRVIgUHVibGljIFJvb3QgQ2xhc3MwHhcNMjUwNjE3MTAyMDEyWhcNMjkwNjE2MjEwMDAwWjCBjzELMAkGA1UEBhMCS1IxFDASBgNVBAgM
C1NvdXRoIEtvcmVhMQ4wDAYDVQQHDAVTdXdvbjEmMCQGA1UECgwdU2Ftc3VuZyBFbGVjdHJvbmljcyBDby4sIEx0ZC4xCzAJBgNVBAsMAlZEMSUw
IwYDVQQDDBxWRCBERVZFTE9QRVIgUHVibGljIENBIENsYXNzMIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEAymA8xOpycAu11WBrw4n2
+mIdXfA9jzgEI3wYdn7o2o4H5o22jihR8aEpsrhW+GTgi+90GxUGwO+o/Nwp5IFp2alNyunF251uVmsj1WtHBdWy31ex811H6dR0EfJeK5Ksb0Xo
OLbQP0+K6UM6ojXpYk1Q0aWBoIYDImgu4zsB75Q30KGVlYqvvUtr0KVNao9LhPLWda3hqe2qwFZSwd1d9N+hHO6xPrtnjO2cx63kPeWJ3GLmO/0p
hb+UdMQcGJ2KBpApb/WhN+uDjucvAOwbMFOU3NymS7BWZzS6/Rca8WEJkY0XBGndUaniYiqOUisQ5aP8I5HIP9EoM/wtk/ldy1CVckX1DyI1o/ZU
QWPXzPsb0/cmKOB1N33CFvejvsrJDipIMUW8TgB5qw/WHbiOlyxPDc+G8LjJ2ww1wFw9dGVIYpAslcXGyk7r0gHW939mJhUIwP9xZYwGdPKSgjHg
jAZrWWrE4D1KqEayHVLRhLdhYisHPuqmtuEdbXg32yxCeONdSEz0Z7I2CYn9RKIwBzkuWGjwtCyrvocp0AKANve64h0AV1ttlt4hwLbbnLrFtlF1
RMFv6mcnz8pg6sLHLcKoqVJ50X9ZvMCCj22rlO0FUZ36M1CiV9HJIxH/WoPjftHHuwF+CuJv2kNZuwjTB8dtYpg5PK2sEimB4oJomS8CAwEAAaMQ
MA4wDAYDVR0TBAUwAwEB/zANBgkqhkiG9w0BAQ0FAAOCAQEADtwJOvOAbqqgiLzR9cD6HQ2Fofjcoyj69XjduhL5syzx82ASu2GeZDYOApG9Uwmb
1w1hXl/UHUFHp0Ob/6SV2wXJTZbBMQlOaYEYwB1crToTfSMTJ5t6LuR+mRQvdBHLFM94fRQjQz3ZZOtMsq2WvcWN7ZEUDK1KMh+RP5e7z1GlHCJ0
0lGqNMrqVf0AMRm3iYfT+46/+CL3IY3iWbn2g3e8mPr0U4ZBpAdWawfHRX21oTCU3b5rJ/s1G7dcvkqkvu74HrY4f0dpiRCctgdcVuQnWOPFIlLJ
EkYOiQV1c5Ro/cWUMCo0oR4icvHXb4dPFy+35NUwLfcmza3lFdLgrQ==
"""),
    ("Samsung Author CA Class (2015)", "67:8B:37:7C:8F:11:BE:4C:79:3E:1E:A9:60:37:D7:83:C6:60:B6:77:58:84:9A:02:F4:72:86:4A:B9:97:5D:0C", """
MIIDdTCCAl2gAwIBAgICaFYwDQYJKoZIhvcNAQELBQAwXjEaMBgGA1UECgwRVGl6ZW4gQXNzb2NpYXRpb24xGjAYBgNVBAsMEVRpemVuIEFzc29j
aWF0aW9uMSQwIgYDVQQDDBtUaXplbiBEZXZlbG9wZXJzIFJvb3QgQ2xhc3MwHhcNMTUwMjEwMDEwNDAxWhcNMzAwMjA2MDEwNDAxWjCBijELMAkG
A1UEBhMCS1IxFDASBgNVBAgTC1NvdXRoIEtvcmVhMQ4wDAYDVQQHEwVTdXdvbjEmMCQGA1UEChMdU2Ftc3VuZyBFbGVjdHJvbmljcyBDby4sIEx0
ZC4xCzAJBgNVBAsTAlZEMSAwHgYDVQQDExdTYW1zdW5nIEF1dGhvciBDQSBDbGFzczCCASIwDQYJKoZIhvcNAQEBBQADggEPADCCAQoCggEBAK/i
LAudLDIHXfqj5iLi/Izdo4rXMUdbkXYu9az9TgGfUqOmJi203kFFG1T5TQJfVMaBvry+MKLYPzIUWsTcrjelDYVTWmEMucxm1lJvX0drZfXdi/EK
7TzWEr0sR7ZR4cQuMgv80edK+H0ppFturPumrh/u8yVqTIHQQhfYbOIjW4939BdO5IG03F+8SrN5Udoe/YCtKPS3najZRxx3WqITVvV3AEKd2Cua
lD/9y4Y+y+V7m90habypqWX2rnoMk5AG86wFyADkzEv0zoIve//atS2cHRGJx7Com/XXU8OBSsDavwf+6h5AVRzr9ETcPTYoRrqt0g5h++xyckvG
JKcCAwEAAaMQMA4wDAYDVR0TBAUwAwEB/zANBgkqhkiG9w0BAQsFAAOCAQEAM4cZsU/keJf7D7blzloKbt2a+iuVs6AVR0P/OjB49vmFyozm8oZR
cWmxzFSb4+yz5GOjCZtpynKgJWfQzL8JZ8zJW8OfMznRFn+sGDMvX3XsDrKkwsrtV0rs5E8WMqYmvH1TmFI9SvP3wgV/nKObF2mgyzZC+czZsfUS
yNSJxOduNreLA111I7Zyibq+ulwrEs9EltuetBDih2g6XXH60ggXAr7myuCgfn8IW6zSZB3oA0Vc/CIOP9UEfm0LhrW28RgtDMWOXz8QygtMoKZ6
R9TrG9S7cJP0rWeZisyQ7LE4Aasrk7HNYn1Be+g2m4cUTvs6fLLwyQpARYZJwRHBMg==
"""),
    ("VD DEVELOPER Public CA Class (2014)", "36:6C:8B:A5:7B:C4:6E:06:3E:6E:30:9A:5D:80:71:38:16:5E:9A:22:7C:83:87:AF:93:7F:44:87:FA:BA:A3:1B", """
MIIDrTCCApWgAwIBAgIBATANBgkqhkiG9w0BAQsFADCBkTELMAkGA1UEBhMCS1IxFDASBgNVBAgMC1NvdXRoIEtvcmVhMQ4wDAYDVQQHDAVTdXdv
bjEmMCQGA1UECgwdU2Ftc3VuZyBFbGVjdHJvbmljcyBDby4sIEx0ZC4xCzAJBgNVBAsMAlZEMScwJQYDVQQDDB5WRCBERVZFTE9QRVIgUHVibGlj
IFJvb3QgQ2xhc3MwHhcNMTQxMjE5MDkyOTQyWhcNMjkxMjE1MDkyOTQyWjCBjzELMAkGA1UEBhMCS1IxFDASBgNVBAgMC1NvdXRoIEtvcmVhMQ4w
DAYDVQQHDAVTdXdvbjEmMCQGA1UECgwdU2Ftc3VuZyBFbGVjdHJvbmljcyBDby4sIEx0ZC4xCzAJBgNVBAsMAlZEMSUwIwYDVQQDDBxWRCBERVZF
TE9QRVIgUHVibGljIENBIENsYXNzMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAr9u+prHP0MtGDqQmDtIpFuFKD1mCmYPEA4OZ6zRH
3f3t9cUmXtmAGEDPinCHpw9UdGU3JkNnNUd6dFf2HkFBIm8+LepRxR/rEmkHsBHFaLbTDVNZnwBXVs82eyMl9wonLp74otysnLAtEA968r7MH5Ww
wkF73W2vtOqA+PpGOH31LAeLFNPajAVCgqiaIKn8eFQuLta2dNrXcZXia+GTXz0PZ0oEs6k1cphhkbe+uV5NL/qWDjF5X1rIGxz/58AwxfF73wP7
QPY9Z34vwai0tcUvGAkNXW60FjTj6iZ2N/UxPsuhNa1sSv2srxhWSBAklC3L4A9C6o8sP91WkkdXIQIDAQABoxAwDjAMBgNVHRMEBTADAQH/MA0G
CSqGSIb3DQEBCwUAA4IBAQCnzmtVT7Zr8BjemLmZu/mLmGizAl/QaufSyCLaPVnUlgdReeMdjBvtvNlM9/EJecxiWhAakiZFA664lisAjQjL3bRE
P9HjOSSDhvx8GNLigjRKOJVivFxz0E4C7K/d9wBlstNCsTe2dRW0mhV+7l1kvbqByfi3kzUrJxaTOev/DxaPs9qofe/+Fvor5AcQXiKJ7wuva5Hv
YZq1z3f3XuEy/tIhv2fkto09aZTNHNjeHeqiAUQFNrtv8NbHQZZKKaZQbnrT2h4HjtfuzAHaFt1EaO7l2TRE+OEJIpSkKT081kT1zqSmnj38acW/
+ExcY7fABrT3oigLsXPBsYxjSAtn
"""),
]

OPENSSL = "openssl"
_SECRETS = []


class Fail(Exception):
    pass


def log(msg):
    print(f"[samsung_cert] {msg}", flush=True)


def keep_secret(*values):
    for v in values:
        if v and len(v) >= 4:
            _SECRETS.extend({v, urllib.parse.quote(v, safe=""), urllib.parse.quote_plus(v)})


def redact(text):
    for s in sorted(_SECRETS, key=len, reverse=True):
        text = text.replace(s, "***")
    return text


def mask(duid):
    return f"{duid[:4]}... ({len(duid)} chars)"


def duration(seconds):
    return f"{seconds // 60} min" if seconds >= 120 else f"{seconds} s"


# ---------------------------------------------------------------------------------------------------------- files

def ensure_private_dir(path):
    os.makedirs(path, mode=0o700, exist_ok=True)
    os.chmod(path, 0o700)


def write_private(path, data):
    """Atomic write with mode 600 (never world-readable, not even for a moment)."""
    if isinstance(data, str):
        data = data.encode()
    tmp = f"{path}.tmp{os.getpid()}"
    fd = os.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    try:
        with os.fdopen(fd, "wb") as f:
            f.write(data)
        os.chmod(tmp, 0o600)
        os.replace(tmp, path)
    except BaseException:
        if os.path.exists(tmp):
            os.unlink(tmp)
        raise


def read_env(path):
    values = {}
    with open(path) as f:
        for line in f:
            line = line.strip()
            if line and not line.startswith("#") and "=" in line:
                k, v = line.split("=", 1)
                values[k.strip()] = v.strip().strip("'\"")
    return values


def new_password():
    """24 characters [A-Za-z0-9] with upper, lower and digit: safe in shell, MSBuild and openssl, meets Samsung's rule."""
    alphabet = string.ascii_letters + string.digits
    while True:
        p = "".join(secrets.choice(alphabet) for _ in range(24))
        if any(c.islower() for c in p) and any(c.isupper() for c in p) and any(c.isdigit() for c in p):
            return p


def read_duids(paths):
    duids = []
    for p in paths:
        with open(os.path.expanduser(p)) as f:
            text = f.read()
        for raw in re.split(r"[\s,;]+", text):
            d = raw.strip()
            if not d:
                continue
            if not re.fullmatch(r"[A-Za-z0-9#.\-:=]{4,128}", d):
                raise Fail(f"{p}: an entry is not a DUID ({len(d)} chars)")
            if d not in duids:
                duids.append(d)
    if not duids:
        raise Fail("no DUID given (--duids-file)")
    if len(duids) > MAX_DUIDS:
        raise Fail(f"{len(duids)} DUIDs; Samsung allows at most {MAX_DUIDS} per distributor certificate")
    return duids


# -------------------------------------------------------------------------------------------------------- openssl

def openssl(*args, env=None):
    full_env = dict(os.environ)
    full_env.update(env or {})
    r = subprocess.run([OPENSSL, *args], capture_output=True, env=full_env)
    if r.returncode != 0:
        err = r.stderr.decode("utf-8", "replace").strip()
        raise Fail(f"openssl {args[0]} failed: {redact(err[-600:])}")
    return r.stdout


def conf_escape(value):
    # openssl config: '#' starts a comment, '$' expands variables; a backslash makes any character literal.
    return re.sub(r"([^A-Za-z0-9 ])", r"\\\1", value)


def make_key(work, name):
    key = os.path.join(work, name + ".key")
    openssl("genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:2048", "-out", key)
    os.chmod(key, 0o600)
    return key


def make_csr(work, name, key, dn, uris=None):
    lines = ["[req]", "prompt = no", "distinguished_name = dn", "utf8 = yes", "string_mask = utf8only"]
    if uris:
        lines.append("req_extensions = ext")
    lines += ["", "[dn]"] + [f"{k} = {conf_escape(v)}" for k, v in dn]
    if uris:
        lines += ["", "[ext]", "subjectAltName = @alt", "", "[alt]"]
        lines += [f"URI.{i} = {conf_escape(u)}" for i, u in enumerate(uris, 1)]
    cfg = os.path.join(work, name + ".cnf")
    write_private(cfg, "\n".join(lines) + "\n")
    csr = os.path.join(work, name + ".csr")
    openssl("req", "-new", "-config", cfg, "-key", key, "-sha512", "-out", csr)
    with open(csr, "rb") as f:
        return f.read()


def make_p12(key, leaf_pem, ca_pem, password, work):
    """Returns the PKCS#12 bytes (key + [leaf, CA]) after checking MAC and contents."""
    leaf = os.path.join(work, "leaf.pem")
    ca = os.path.join(work, "ca.pem")
    write_private(leaf, leaf_pem)
    write_private(ca, ca_pem)
    tmp = os.path.join(work, "out.p12")
    env = {"NAVI_P12_PASS": password}
    openssl("pkcs12", "-export", "-in", leaf, "-inkey", key, "-certfile", ca, "-name", P12_NAME,
            "-keypbe", "PBE-SHA1-3DES", "-certpbe", "PBE-SHA1-3DES", "-macalg", "sha1",
            "-passout", "env:NAVI_P12_PASS", "-out", tmp, env=env)
    certs = openssl("pkcs12", "-in", tmp, "-passin", "env:NAVI_P12_PASS", "-nokeys", env=env)
    if certs.count(b"-----BEGIN CERTIFICATE-----") != 2:
        raise Fail("expected leaf + CA in the PKCS#12")
    with open(tmp, "rb") as f:
        data = f.read()
    os.unlink(tmp)
    return data


def check_p12_password(path, password):
    try:
        openssl("pkcs12", "-in", path, "-passin", "env:NAVI_P12_PASS", "-noout", env={"NAVI_P12_PASS": password})
        return True
    except Fail:
        return False


def cert_field(pem, *flags):
    tmp = tempfile.NamedTemporaryFile("w", suffix=".pem", delete=False)
    try:
        tmp.write(pem)
        tmp.close()
        return openssl("x509", "-in", tmp.name, "-noout", *flags).decode("utf-8", "replace").strip()
    finally:
        os.unlink(tmp.name)


def subject_alt_names(pem):
    """The certificate's SAN entries ("URI:URN:tizen:deviceid=…"). From -text, not -ext: macOS's own openssl
    (LibreSSL 3.3) has no x509 -ext, and -text prints the same line in both."""
    lines = cert_field(pem, "-text").splitlines()
    for i, line in enumerate(lines[:-1]):
        if line.strip().startswith("X509v3 Subject Alternative Name:"):
            return {s.strip() for s in lines[i + 1].split(",") if s.strip()}
    return set()


# ------------------------------------------------------------------------------------- DER / RSA (CA selection)

def _tlv(b, i):
    tag = b[i]
    n = b[i + 1]
    i += 2
    if n & 0x80:
        k = n & 0x7F
        n = int.from_bytes(b[i:i + k], "big")
        i += k
    return tag, i, i + n


def _children(b, start, end):
    out = []
    while start < end:
        tag, vs, ve = _tlv(b, start)
        out.append((tag, start, vs, ve))
        start = ve
    return out


def pem_to_der(pem):
    m = re.search(r"-----BEGIN CERTIFICATE-----(.*?)-----END CERTIFICATE-----", pem, re.S)
    return base64.b64decode(re.sub(r"\s", "", m.group(1) if m else pem))


def der_to_pem(der):
    b64 = base64.b64encode(der).decode()
    return "-----BEGIN CERTIFICATE-----\n" + "\n".join(b64[i:i + 64] for i in range(0, len(b64), 64)) + \
        "\n-----END CERTIFICATE-----\n"


_DIGESTS = {  # signature algorithm OID (DER value) -> (hash, DigestInfo prefix)
    bytes.fromhex("2a864886f70d010105"): ("sha1", "3021300906052b0e03021a05000414"),
    bytes.fromhex("2a864886f70d01010b"): ("sha256", "3031300d060960864801650304020105000420"),
    bytes.fromhex("2a864886f70d01010c"): ("sha384", "3041300d060960864801650304020205000430"),
    bytes.fromhex("2a864886f70d01010d"): ("sha512", "3051300d060960864801650304020305000440"),
}


def _cert_parts(der):
    _, vs, ve = _tlv(der, 0)
    tbs, alg, sig = _children(der, vs, ve)[:3]
    tbs_fields = _children(der, tbs[2], tbs[3])
    if tbs_fields[0][0] == 0xA0:  # explicit version
        tbs_fields = tbs_fields[1:]
    spki = tbs_fields[5]
    oid = _children(der, alg[2], alg[3])[0]
    return der[tbs[1]:tbs[3]], der[oid[2]:oid[3]], der[sig[2] + 1:sig[3]], spki, der


def _rsa_key(der, spki):
    _, _, bit_vs, bit_ve = _children(der, spki[2], spki[3])[1]  # BIT STRING: unused-bits byte, RSAPublicKey
    key = der[bit_vs + 1:bit_ve]
    _, vs, ve = _tlv(key, 0)
    (_, _, ns, ne), (_, _, es, ee) = _children(key, vs, ve)[:2]
    return int.from_bytes(key[ns:ne], "big"), int.from_bytes(key[es:ee], "big")


def signed_by(leaf_der, ca_der):
    """True if ca_der's RSA key verifies leaf_der's PKCS#1 v1.5 signature."""
    try:
        tbs, oid, sig, _, _ = _cert_parts(leaf_der)
        _, _, _, spki, _ = _cert_parts(ca_der)
        n, e = _rsa_key(ca_der, spki)
        hash_name, prefix = _DIGESTS[oid]
    except (KeyError, IndexError, ValueError):
        return False
    k = (n.bit_length() + 7) // 8
    if len(sig) != k:
        return False
    em = pow(int.from_bytes(sig, "big"), e, n).to_bytes(k, "big")
    t = bytes.fromhex(prefix) + hashlib.new(hash_name, tbs).digest()
    return em == b"\x00\x01" + b"\xff" * (k - len(t) - 3) + b"\x00" + t


def known_cas():
    cas = []
    for name, fingerprint, body in CA_CERTS:
        der = base64.b64decode("".join(body.split()))
        if hashlib.sha256(der).hexdigest().upper() != fingerprint.replace(":", ""):
            raise Fail(f"embedded CA '{name}' does not match its fingerprint")
        cas.append((name, der_to_pem(der)))
    return cas


def choose_ca(leaf_pem, candidates, what):
    leaf_der = pem_to_der(leaf_pem)
    for name, pem in candidates:
        if signed_by(leaf_der, pem_to_der(pem)):
            return name, pem
    issuer = cert_field(leaf_pem, "-issuer")
    raise Fail(f"{what}: issued by an unknown CA ({issuer}); not packaging a chain the TV would reject")


def pem_certs(data, what):
    text = data.decode("utf-8", "replace")
    blocks = re.findall(r"-----BEGIN CERTIFICATE-----[A-Za-z0-9+/=\s]+?-----END CERTIFICATE-----", text)
    if blocks:
        return [der_to_pem(pem_to_der(b)) for b in blocks]
    compact = re.sub(r"\s+", "", text)
    if len(compact) > 500 and re.fullmatch(r"[A-Za-z0-9+/]+=*", compact):
        der = base64.b64decode(compact)
        if der[:1] == b"\x30":
            return [der_to_pem(der)]
    raise Fail(f"{what}: Samsung's answer is not a certificate ({len(data)} bytes: {redact(text[:120])!r})")


# --------------------------------------------------------------------------------------------- login callback

PAGE = """<!doctype html><html><head><meta charset="utf-8"><title>Samsung-Anmeldung</title></head>
<body style="font-family:-apple-system,Helvetica,sans-serif;text-align:center;padding:60px">
<h1>%s</h1><p>%s</p></body></html>"""


def parse_callback(raw):
    """Samsung posts code=<URL-encoded JSON> (form body; GET query as fallback). Returns the token fields or None."""
    for pair in raw.split("&"):
        key, sep, value = pair.partition("=")
        if key != "code" or not sep:
            continue
        for decode in (urllib.parse.unquote_plus, urllib.parse.unquote):
            try:
                data = json.loads(decode(value))
            except ValueError:
                continue
            if isinstance(data, dict) and data.get("access_token") and data.get("userId"):
                return {"access_token": str(data["access_token"]), "user_id": str(data["userId"]),
                        "email": str(data.get("inputEmailID") or "")}
            if isinstance(data, dict):
                log(f"login callback without token (fields: {', '.join(sorted(map(str, data)))})")
    return None


class CallbackServer:
    """Loopback-only listener on 127.0.0.1 and ::1 (a browser may resolve localhost to either)."""

    def __init__(self, port):
        self.results = queue.Queue()
        self.servers = []
        handler = self._handler()
        for family, host in ((socket.AF_INET, "127.0.0.1"), (socket.AF_INET6, "::1")):
            cls = type("Server", (http.server.ThreadingHTTPServer,), {"address_family": family, "daemon_threads": True})
            try:
                srv = cls((host, port), handler)
            except OSError:
                if family == socket.AF_INET:
                    raise
                continue
            self.servers.append(srv)
            threading.Thread(target=srv.serve_forever, daemon=True).start()

    def _handler(self):
        results = self.results

        class Handler(http.server.BaseHTTPRequestHandler):
            server_version = "navi-cert"
            sys_version = ""

            def log_message(self, *args):  # the default logs request lines, which may carry the token
                pass

            def reply(self, status, title, text):
                body = (PAGE % (title, text)).encode()
                self.send_response(status)
                self.send_header("Content-Type", "text/html; charset=utf-8")
                self.send_header("Content-Length", str(len(body)))
                self.send_header("Cache-Control", "no-store")
                self.send_header("Connection", "close")
                self.end_headers()
                self.wfile.write(body)

            def handle_raw(self, raw):
                auth = parse_callback(raw)
                if auth is None:
                    self.reply(400, "Keine Anmeldung erhalten", "Die Antwort enthielt kein Token. Bitte erneut anmelden.")
                    log("callback without a usable token; still waiting")
                    return
                self.reply(200, "Anmeldung erhalten", "Du kannst dieses Fenster schliessen. "
                           "Die Zertifikate werden jetzt im Terminal erstellt.")
                results.put(auth)

            def do_GET(self):
                path, _, query = self.path.partition("?")
                if path != CALLBACK_PATH:
                    return self.reply(404, "Not found", "")
                self.handle_raw(query)

            def do_POST(self):
                path, _, query = self.path.partition("?")
                length = int(self.headers.get("Content-Length") or 0)
                body = self.rfile.read(min(length, 1 << 20)).decode("utf-8", "replace") if length > 0 else ""
                if path != CALLBACK_PATH:
                    return self.reply(404, "Not found", "")
                self.handle_raw(body or query)

        return Handler

    def wait(self, timeout):
        deadline = time.monotonic() + timeout
        next_note = time.monotonic() + 120
        while True:
            left = deadline - time.monotonic()
            if left <= 0:
                raise Fail(f"no Samsung login within {duration(timeout)}; run the command again for a new URL")
            try:
                return self.results.get(timeout=min(left, 5))
            except queue.Empty:
                if time.monotonic() >= next_note:
                    log(f"still waiting for the Samsung login ({int(left // 60)} min left)")
                    next_note += 120

    def close(self):
        for srv in self.servers:
            srv.shutdown()
            srv.server_close()


def port_free(port):
    for family, host in ((socket.AF_INET, "127.0.0.1"), (socket.AF_INET6, "::1")):
        try:
            with socket.socket(family, socket.SOCK_STREAM) as s:
                s.settimeout(0.5)
                if s.connect_ex((host, port)) == 0:
                    return False
        except OSError:
            pass
    return True


def login_url(port):
    # Verbatim the official extension's literal (redirect_uri not encoded), for its port.
    return (f"{LOGIN_BASE}?serviceID={SERVICE_ID}&actionID=StartOAuth2&accessToken=Y"
            f"&redirect_uri=http://localhost:{port}{CALLBACK_PATH}")


# ------------------------------------------------------------------------------------------------ Samsung CA

class SamsungCA:
    def __init__(self, insecure_tls=False):
        self.context = ssl._create_unverified_context() if insecure_tls else ssl.create_default_context()

    def _post(self, url, fields, filename, csr):
        boundary = "----navi" + secrets.token_hex(12)
        parts = [f'--{boundary}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode()
                 for k, v in fields]
        parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="csr"; filename="{filename}"\r\n'
                     f"Content-Type: application/octet-stream\r\n\r\n".encode() + csr + b"\r\n")
        parts.append(f"--{boundary}--\r\n".encode())
        req = urllib.request.Request(url, data=b"".join(parts), method="POST", headers={
            "Content-Type": f"multipart/form-data; boundary={boundary}", "User-Agent": "tizen-cert-client",
            "Accept": "*/*"})
        short = url.replace(CA_BASE, "")
        try:
            with urllib.request.urlopen(req, timeout=60, context=self.context) as r:
                data = r.read()
        except urllib.error.HTTPError as e:
            raise Fail(describe_error(short, e.code, e.read()))
        except ssl.SSLCertVerificationError as e:
            raise Fail(f"{short}: TLS certificate not trusted ({e.reason}); --insecure-tls skips the check "
                       "(Samsung's own clients do)")
        except (urllib.error.URLError, OSError) as e:
            raise Fail(f"{short}: {redact(str(e))}")
        if not data.strip():
            raise Fail(f"{short}: empty answer")
        return data

    def preflight(self):
        """Reach the CA before the owner logs in: without credentials it must answer HTTP 400 with JSON."""
        req = urllib.request.Request(AUTHOR_URL, headers={"User-Agent": "tizen-cert-client"})
        try:
            urllib.request.urlopen(req, timeout=20, context=self.context).close()
        except urllib.error.HTTPError as e:
            if e.code in (400, 401, 405):
                return
            raise Fail(f"Samsung CA preflight: HTTP {e.code}")
        except ssl.SSLCertVerificationError as e:
            raise Fail(f"Samsung CA preflight: TLS certificate not trusted ({e.reason}); see --insecure-tls")
        except (urllib.error.URLError, OSError) as e:
            raise Fail(f"Samsung CA not reachable ({e}); check the network and run again")

    def author(self, csr, auth):
        return self._post(AUTHOR_URL, [("access_token", auth["access_token"]), ("user_id", auth["user_id"]),
                                       ("platform", "VD")], "author.csr", csr)

    def distributor(self, csr, auth):
        fields = [("access_token", auth["access_token"]), ("user_id", auth["user_id"]),
                  ("privilege_level", PRIVILEGE), ("developer_type", "Individual"), ("platform", "VD")]
        profile = None
        try:
            profile = self._post(DISTRIBUTOR_V1_URL, fields, "distributor.csr", csr)
        except Fail as e:  # the TV only needs the v3 certificate; reisxd/tizen.js skips this call entirely
            log(f"warning: v1 device profile failed, continuing with v3: {e}")
        return profile, self._post(DISTRIBUTOR_V3_URL, fields, "distributor.csr", csr)


def describe_error(where, status, body):
    if status == 403:
        return f"{where}: rate limited by Samsung (HTTP 403); wait a while and run again"
    text = body.decode("utf-8", "replace")
    try:
        err = json.loads(text).get("error", {}) or {}
    except (ValueError, AttributeError):
        err = {}
    code, st = str(err.get("code", "")), str(err.get("status", ""))
    desc = err.get("description") or text[:300]
    hint = ""
    if st == "401" and code == "303":
        hint = " (the Samsung account has no e-mail address: add one at " \
               "https://account.samsung.com/membership/getProfileInfo.do and run again)"
    return redact(f"{where}: HTTP {status} {err.get('name', '')} code={code}: {desc}{hint}")


# ----------------------------------------------------------------------------------------------------- the run

def run(out, duids, issuer, author_name, distributor_only, force, timeout, url_file, open_browser,
        extra_cas=(), fake_login=None):
    ensure_private_dir(out)
    author_p12, dist_p12 = os.path.join(out, "author.p12"), os.path.join(out, "distributor.p12")
    env_path = os.path.join(out, "signing.env")

    author_pass = None
    if distributor_only:
        if not (os.path.exists(author_p12) and os.path.exists(env_path)):
            raise Fail(f"--distributor-only needs author.p12 and signing.env in {out}")
        author_pass = read_env(env_path).get("AuthorPass", "")
        keep_secret(author_pass)
        if not check_p12_password(author_p12, author_pass):
            raise Fail("AuthorPass in signing.env does not open author.p12")
    elif not force and any(os.path.exists(p) for p in (author_p12, dist_p12)):
        raise Fail(f"{out} already holds certificates. Updates of Navi need the SAME author certificate: use "
                   "--distributor-only to add TVs, or --force to make a new author (old files go to a backup folder)")

    work = tempfile.mkdtemp(prefix=".work-", dir=out)  # mode 700, inside the private folder, removed at the end
    server = None
    try:
        a_key = None if distributor_only else make_key(work, "author")
        a_csr = None if distributor_only else make_csr(work, "author", a_key, [("CN", author_name)])
        d_key = make_key(work, "distributor")
        log("keys made locally (RSA 2048; CSRs SHA-512)")

        port = DEFAULT_PORT
        while not port_free(port) and port < DEFAULT_PORT + 20:
            port += 1
        if port != DEFAULT_PORT:
            log(f"warning: port {DEFAULT_PORT} is busy, using {port} (the official client always uses {DEFAULT_PORT})")
        try:
            server = CallbackServer(port)
        except OSError as e:
            raise Fail(f"cannot listen on 127.0.0.1:{port} ({e.strerror}); close what uses it and run again")
        url = login_url(port)
        if url_file:
            write_private(url_file, url + "\n")
        log(f"waiting for the Samsung login on http://localhost:{port}{CALLBACK_PATH} "
            f"(up to {duration(timeout)}; open the URL in a browser on this Mac)")
        print(f"LOGIN URL: {url}", flush=True)
        if url_file:
            log(f"login URL also written to {url_file}")
        if open_browser:
            subprocess.run(["open", url], check=False)
        if fake_login:
            fake_login(port)
        auth = server.wait(timeout)
        keep_secret(auth["access_token"], auth["user_id"], auth["email"])
        server.close()
        server = None
        email = auth["email"]
        if email and not re.fullmatch(r"[^\s@]+@[^\s@]+", email):
            email = ""
        log(f"Samsung login received (account e-mail {'present' if email else 'missing: CSR without e-mail'})")

        dn = [("CN", "TizenSDK")] + ([("emailAddress", email)] if email else [])
        uris = ["URN:tizen:packageid="] + [f"URN:tizen:deviceid={d}" for d in duids]
        d_csr = make_csr(work, "distributor", d_key, dn, uris)

        cas = known_cas() + list(extra_cas)
        results = {}
        if not distributor_only:
            log("requesting the author certificate")
            leaf, *chain = pem_certs(issuer.author(a_csr, auth), "author certificate")
            results["author"] = (a_key, leaf, choose_ca(leaf, cas + [(f"chain {i}", c) for i, c in enumerate(chain)],
                                                        "author certificate"))
        log(f"requesting the distributor certificate ({PRIVILEGE}, {len(duids)} DUID(s))")
        profile, dist_answer = issuer.distributor(d_csr, auth)
        leaf, *chain = pem_certs(dist_answer, "distributor certificate")
        sans = subject_alt_names(leaf)
        missing = [d for d in duids if f"URI:URN:tizen:deviceid={d}" not in sans]
        if missing:
            raise Fail(f"distributor certificate lacks {len(missing)} DUID(s): " + ", ".join(map(mask, missing)))
        results["distributor"] = (d_key, leaf, choose_ca(leaf, cas + [(f"chain {i}", c) for i, c in enumerate(chain)],
                                                         "distributor certificate"))

        # Everything issued: only now replace files (older ones are moved, never deleted).
        replaced = [p for p in ((dist_p12,) if distributor_only else (author_p12, dist_p12, env_path))
                    if os.path.exists(p)]
        if replaced:
            backup = os.path.join(out, "backup-" + datetime.datetime.now().strftime("%Y%m%d-%H%M%S"))
            ensure_private_dir(backup)
            for p in replaced:
                shutil.copy2(p, os.path.join(backup, os.path.basename(p)))
            if distributor_only and os.path.exists(env_path):
                shutil.copy2(env_path, os.path.join(backup, "signing.env"))
            log(f"previous files copied to {backup}")

        author_pass = author_pass or new_password()
        dist_pass = new_password()
        keep_secret(author_pass, dist_pass)
        lines, built = [], []
        for kind, password in (("author", author_pass), ("distributor", dist_pass)):
            if kind not in results:
                continue
            key, leaf, (ca_name, ca_pem) = results[kind]
            target = author_p12 if kind == "author" else dist_p12
            built.append((target, make_p12(key, leaf, ca_pem, password, work), kind, leaf))
            until = cert_field(leaf, "-enddate").split("=", 1)[-1]
            lines.append(f"{os.path.basename(target):16} {target}  (CA: {ca_name}; valid until {until})")
        for target, data, kind, leaf in built:  # both PKCS#12 are good: now put them and the passwords in place
            write_private(target, data)
            write_private(os.path.join(out, f"{kind}.crt"), leaf)
        if profile:
            write_private(os.path.join(out, "device-profile.xml"), profile)
        stamp = datetime.date.today().isoformat()
        write_private(env_path, f"# Passwords for author.p12 and distributor.p12 (tools/samsung_cert.py, {stamp}).\n"
                                f"# Secret: never commit or print. Back up together with author.p12.\n"
                                f"AuthorPass={author_pass}\nDistributorPass={dist_pass}\n")
        for line in lines:
            log(line)
        log(f"signing.env      {env_path}  (AuthorPass, DistributorPass; mode 600)")
        log("DUIDs in the distributor certificate: " + ", ".join(map(mask, duids)))
        log("BACK UP author.p12 + signing.env (e.g. password manager / encrypted backup): every update of the app "
            "on a TV must be signed with this same author certificate; a new one means uninstalling the app first.")
    finally:
        if server:
            server.close()
        shutil.rmtree(work, ignore_errors=True)


# -------------------------------------------------------------------------------------------------- self test

class FakeCA:
    """Offline stand-in for Samsung's CA: root -> intermediate -> leaf (SAN copied from the CSR)."""

    def __init__(self, work):
        self.work = work
        sub = lambda n: os.path.join(work, n)
        write_private(sub("ca.ext"), "[v3_ca]\nbasicConstraints = critical,CA:TRUE\n")
        openssl("req", "-x509", "-newkey", "rsa:2048", "-noenc", "-keyout", sub("root.key"), "-out", sub("root.pem"),
                "-subj", "/CN=Navi selftest root", "-days", "3", "-addext", "basicConstraints=critical,CA:TRUE")
        openssl("req", "-new", "-newkey", "rsa:2048", "-noenc", "-keyout", sub("inter.key"), "-out", sub("inter.csr"),
                "-subj", "/CN=Navi selftest CA")
        openssl("x509", "-req", "-in", sub("inter.csr"), "-CA", sub("root.pem"), "-CAkey", sub("root.key"),
                "-set_serial", "2", "-days", "3", "-sha256", "-extfile", sub("ca.ext"), "-extensions", "v3_ca",
                "-out", sub("inter.pem"))
        with open(sub("inter.pem")) as f:
            self.ca_pem = f.read()

    def _sign(self, csr, name):
        sub = lambda n: os.path.join(self.work, n)
        write_private(sub(name + ".in.csr"), csr)
        return openssl("x509", "-req", "-in", sub(name + ".in.csr"), "-CA", sub("inter.pem"), "-CAkey",
                       sub("inter.key"), "-set_serial", str(secrets.randbits(63)), "-days", "3", "-sha256",
                       "-copy_extensions", "copyall")

    def author(self, csr, auth):
        assert auth["access_token"] == "selftest-token-0123456789"
        return self._sign(csr, "author")

    def distributor(self, csr, auth):
        return b"<profile/>", self._sign(csr, "distributor")


def fake_browser(port):
    def go():
        time.sleep(0.5)
        base = f"http://localhost:{port}"
        for path, body in (("/favicon.ico", None), (CALLBACK_PATH, b"state=x"),
                           (CALLBACK_PATH, ("code=" + urllib.parse.quote_plus(json.dumps({
                               "access_token": "selftest-token-0123456789", "userId": "selftest-user",
                               "inputEmailID": "selftest+navi@example.com", "access_token_expires_in": "86400"})))
                            .encode())):
            try:
                urllib.request.urlopen(urllib.request.Request(base + path, data=body), timeout=5).close()
            except urllib.error.HTTPError as e:
                log(f"selftest browser: {path} -> HTTP {e.code} (expected)")
    threading.Thread(target=go, daemon=True).start()


def selftest(directory):
    directory = os.path.abspath(os.path.expanduser(directory))
    ensure_private_dir(directory)
    ca_work = tempfile.mkdtemp(prefix=".fakeca-", dir=directory)
    try:
        fake = FakeCA(ca_work)
        duids = ["SELFTEST0001A", "SELFTEST0002B"]
        run(directory, duids, fake, "Navi", False, True, 60, os.path.join(directory, "login-url.txt"), False,
            extra_cas=[("Navi selftest CA", fake.ca_pem)], fake_login=fake_browser)
        env = read_env(os.path.join(directory, "signing.env"))
        for kind, var in (("author", "AuthorPass"), ("distributor", "DistributorPass")):
            assert check_p12_password(os.path.join(directory, f"{kind}.p12"), env[var]), kind
        sans = subject_alt_names(open(os.path.join(directory, "distributor.crt")).read())
        assert "URI:URN:tizen:packageid=" in sans and all(f"URI:URN:tizen:deviceid={d}" in sans for d in duids), sans
        subject = cert_field(open(os.path.join(directory, "distributor.crt")).read(), "-subject")
        assert "CN=TizenSDK" in subject and "emailAddress=selftest+navi@example.com" in subject, subject
        # Negative path of the CA choice: no embedded Samsung CA may claim a leaf it did not sign.
        assert not any(signed_by(pem_to_der(open(os.path.join(directory, "author.crt")).read()), pem_to_der(p))
                       for _, p in known_cas())
        log("selftest passed")
    finally:
        shutil.rmtree(ca_work, ignore_errors=True)


def main():
    global OPENSSL
    ap = argparse.ArgumentParser(description="Samsung TV author + distributor certificates (Public) for Tizen "
                                             "developer mode, without Tizen Studio.")
    ap.add_argument("--duids-file", action="append", default=[], help="file with one or more DUIDs (repeatable)")
    ap.add_argument("--out", default="~/.config/navi-tizen", help="output folder (mode 700)")
    ap.add_argument("--author-name", default="Navi", help="CN of the author certificate (default: Navi)")
    ap.add_argument("--distributor-only", action="store_true", help="keep author.p12/AuthorPass, new distributor")
    ap.add_argument("--force", action="store_true", help="replace existing certificates (backup copy kept)")
    ap.add_argument("--timeout", type=int, default=900, help="seconds to wait for the login (default 900)")
    ap.add_argument("--url-file", help="where to write the login URL (default <out>/login-url.txt)")
    ap.add_argument("--open", action="store_true", help="also open the login URL in the default browser")
    ap.add_argument("--insecure-tls", action="store_true", help="do not verify the CA's TLS certificate")
    ap.add_argument("--openssl", default=shutil.which("openssl") or "openssl", help="openssl binary")
    ap.add_argument("--selftest", metavar="DIR", help="offline run with a fake CA and a fake login into DIR")
    args = ap.parse_args()
    OPENSSL = args.openssl
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(143))
    try:
        if args.selftest:
            selftest(args.selftest)
            return 0
        if not re.fullmatch(r"[A-Za-z0-9 ._\-]{1,64}", args.author_name):
            raise Fail("--author-name: letters, digits, space, . _ - only")
        out = os.path.abspath(os.path.expanduser(args.out))
        duids = read_duids(args.duids_file)
        keep_secret(*duids)
        log(f"{len(duids)} DUID(s): " + ", ".join(map(mask, duids)))
        ca = SamsungCA(args.insecure_tls)
        ca.preflight()
        log("Samsung CA reachable (svdca.samsungqbe.com)")
        url_file = os.path.abspath(os.path.expanduser(args.url_file)) if args.url_file else \
            os.path.join(out, "login-url.txt")
        ensure_private_dir(out)
        run(out, duids, ca, args.author_name, args.distributor_only, args.force, args.timeout, url_file, args.open)
        log("done")
        return 0
    except Fail as e:
        log(f"ERROR: {redact(str(e))}")
        return 1
    except KeyboardInterrupt:
        log("cancelled")
        return 130


if __name__ == "__main__":
    sys.exit(main())
