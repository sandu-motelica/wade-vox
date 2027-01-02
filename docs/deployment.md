# Deploying VoX

How to put VoX on a server with HTTPS, using Docker Compose. Sections 1 to 4 use the free plan of Amazon Web Services (AWS); the rest works on any Linux server with Docker. Prices and terms were read from the official pages on 2 January 2027; check them again before you start. VoX is deployed this way at <https://vox-wade.duckdns.org>.

## What runs

| Container | Role | Reachable from the internet |
|---|---|---|
| `web` | Caddy: HTTPS certificate, dashboard, and the way to both APIs | Ports 80 and 443 |
| `core-api`, `recommendation-api` | The two REST services | Only through `web` |
| `nlp` | Term extraction | No |
| `fuseki` | Triple store | No |
| `semantic-loader` | Loads the ontology and the public taxonomy at every start, then stops | No |

Everything is on one domain: the dashboard at `/`, the Core API at `/api`, the Recommendation API at `/rec`, published resources at `/id/…` and the ontology at `/vocab`.

**The domain is permanent.** It is part of every identifier VoX creates, so choose it once. If it changes later, the existing data keeps the old identifiers and the application no longer finds it.

### Server size

Measured with the production configuration on a simulated server with 2 CPUs and 4 GB of memory:

| | Memory |
|---|---:|
| Whole server after a fresh start, Docker included | 0.7 GB |
| Building the images (peak) | 0.8 GB |
| `fuseki` under load | 0.8 GB |
| `nlp`: idle / the largest page the API accepts | 0.15 / 0.75 GB |
| `core-api` / `recommendation-api` / `web`, peaks | 0.3 / 0.1 / 0.02 GB |

**Use at least 2 CPUs, 4 GB of memory and a 30 GB disk.** The peaks add up to about 2 GB, and the operating system needs its share, so 2 GB is not enough. Building needs less than running, so no larger server is needed for it. Images and build cache take 5 GB.

## Cost

The AWS [free plan](https://docs.aws.amazon.com/awsaccountbilling/latest/aboutv2/free-tier-plans.html) gives new customers $100 of credit for 6 months. In `eu-north-1` (Stockholm):

| Item | Price | 30 days running | 30 days stopped |
|---|---|---:|---:|
| Server `m7i-flex.large`, 2 vCPUs, 8 GB ([prices](https://aws.amazon.com/ec2/pricing/on-demand/)) | $0.10175 / hour | $73.26 | $0 |
| Disk, 30 GB `gp3` ([prices](https://aws.amazon.com/ebs/pricing/)) | $0.0836 / GB-month | $2.51 | $2.51 |
| Public IPv4 address ([prices](https://aws.amazon.com/vpc/pricing/)) | $0.005 / hour | $3.60 | $3.60 |
| **Total** | | **$79.37** | **$6.11** |

The credit covers about 37 days of continuous running, so [stop the server](#stop-and-start-the-server) when nobody uses it. `c7i-flex.large` has 4 GB, the minimum, and costs $71.46 for 30 days. Outgoing traffic is free up to a monthly allowance that VoX does not reach in normal use. The domain, the certificates and all the software are free.

### When real money can be charged

- On the free plan usage is paid only from the credit, and **the card is not charged**. AWS sends an email when 50, 25 and 10 percent of the credit is left.
- When the credit or the 6 months end, AWS closes access to the account and keeps the data for 90 more days.
- Charges become possible only after an upgrade to the paid plan.

**Do not:**

- click **Upgrade plan**, or activate advanced features: there is no way back to the free plan;
- create or join an AWS Organization;
- rely on a budget alert to stop anything. It **only sends an email**.

## 1. Account and budget alert

1. Sign up at <https://aws.amazon.com/free/> and choose the **free** plan.
2. In the [console](https://console.aws.amazon.com/), check the region at the top right. Accounts made with the new sign-up have one fixed region. This guide uses `eu-north-1`; with another region, only the prices and the region name in section 2 change.
3. Open **Billing and Cost Management → Budgets → Create budget → Use a template → Monthly cost budget**. Enter 50 and your email. This also [earns $20 of credit](https://docs.aws.amazon.com/awsaccountbilling/latest/aboutv2/free-tier-plans-activities.html).

The remaining credit is under **Billing and Cost Management → Credits**.

## 2. Server and address

**Server.** In the **EC2** console choose **Launch instance**:

| Setting | Value |
|---|---|
| Name | `vox` |
| Image | Ubuntu Server 24.04 LTS, 64-bit (x86), marked **Free tier eligible** |
| Instance type | `m7i-flex.large` |
| Key pair | **Create new key pair**, name `vox`, type ED25519, format `.pem`. Keep the downloaded file private; it is needed only to copy files |
| Storage | 30 GiB, `gp3` |

Under **Network settings** choose **Edit**, keep the default network, and create a security group with these inbound rules:

| Type | Source | For |
|---|---|---|
| HTTP | Anywhere (`0.0.0.0/0`) | Certificates, and the redirect to HTTPS |
| HTTPS | Anywhere (`0.0.0.0/0`) | The application |
| SSH | Custom: `com.amazonaws.eu-north-1.ec2-instance-connect` | The terminal in the browser |
| SSH | My IP | Copying files from your computer |

Never open SSH to **Anywhere**, which the form proposes.

**Fixed address.** Without it, the server gets another address at every start. Choose **Elastic IPs → Allocate Elastic IP address**, then **Actions → Associate Elastic IP address** and select the instance `vox`.

## 3. Domain

The recommended free option is [DuckDNS](https://www.duckdns.org/). Sign in, add a name, and put the Elastic IP from section 2 in **current ip**. The address does not change, so no update client is needed.

| Free option | Why, or why not |
|---|---|
| **DuckDNS**, `name.duckdns.org` | Ready in a minute, with no renewal and no expiry rule. A volunteer service with no availability guarantee |
| deSEC, `name.dedyn.io` | Also free, but a name unused for 6 months is deleted, and new registrations may be closed |
| No-IP, `name.ddns.net` | The name must be confirmed every 30 days or it is lost |
| eu.org | Free and long-lived, but approved by hand, with no promised time |
| `.me` or `.tech` from the GitHub Student Pack | Free for one year only, then paid, so the identifiers would not last |

Your own domain works in the same way: create an `A` record with the same address.

## 4. Connect and install Docker

In the EC2 console select the instance, then **Connect → EC2 Instance Connect → Connect**. A terminal opens in the browser, as the user `ubuntu`.

On the server, install Git, and Docker from its [official repository](https://docs.docker.com/engine/install/ubuntu/):

```bash
sudo apt update && sudo apt install -y ca-certificates curl git
sudo install -m 0755 -d /etc/apt/keyrings
sudo curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
sudo tee /etc/apt/sources.list.d/docker.sources <<EOF
Types: deb
URIs: https://download.docker.com/linux/ubuntu
Suites: $(. /etc/os-release && echo "${UBUNTU_CODENAME:-$VERSION_CODENAME}")
Components: stable
Architectures: $(dpkg --print-architecture)
Signed-By: /etc/apt/keyrings/docker.asc
EOF
sudo apt update
sudo apt install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo usermod -aG docker "$USER" && exit        # connect again for this to take effect
```

## 5. Configure and start

```bash
git clone https://github.com/sandu-motelica/wade-vox.git && cd wade-vox
cp .env.example .env && chmod 600 .env
openssl rand -base64 48        # the signing key
nano .env
```

In `.env`, set three values. The last two lines only need the `#` removed and your domain filled in:

```
VOX_AUTH_SIGNING_KEY=<the generated key>
COMPOSE_FILE=docker-compose.yml:docker-compose.prod.yml
VOX_DOMAIN=your-name.duckdns.org
```

Start everything:

```bash
docker compose up -d --build
```

The first start takes a few minutes. The command fails, with the reason, if the semantic data cannot be loaded or a value in `.env` is missing.

## 6. Check

```bash
docker compose ps -a                  # all healthy; semantic-loader is "Exited (0)"
D=https://your-name.duckdns.org
curl $D/health
curl $D/rec/health
curl -H 'Accept: text/turtle' $D/vocab | head
```

Then, in a browser:

1. Open the domain, create an account and a collection.
2. Build the extension on your own computer, load `dist/extension` in Chrome, and save a few terms. Both addresses are the domain:

   ```bash
   bash scripts/build-extension.sh --api-url=https://your-name.duckdns.org --dashboard-url=https://your-name.duckdns.org
   ```

3. Publish the collection and open its link in a private window.

### Stop and start the server

In the EC2 console select the instance, then **Instance state → Stop instance**. Never **Terminate**: it deletes the disk. While stopped, only the disk and the address use credit, and the data, the address and the domain stay.

To use it again, choose **Start instance**. The containers start by themselves. Repeat the commands at the top of this section, and if something is missing, run `docker compose up -d`. Do this well before you need the application.

## 7. Update

```bash
bash scripts/backup-rdf.sh
git pull
docker compose up -d --build
docker image prune -f
```

User data, accounts and certificates are in Docker volumes and survive updates, `docker compose down` and restarts of the server. **Never add `-v` to `down`**: it deletes them.

## 8. Backup and restore

```bash
bash scripts/backup-rdf.sh                                      # writes backups/vox-<date>.nq.gz
bash scripts/restore-rdf.sh backups/vox-<date>.nq.gz --force    # replaces everything in the store
```

Both work while the store is closed to the outside. The application is unavailable for a few seconds during a restore. Backups contain password hashes, so keep them private.

Copy them to your own computer, in the folder with the key from section 2. If the connection times out, your address has changed: choose **My IP** again in the security group.

```bash
scp -i vox.pem "ubuntu@your-name.duckdns.org:wade-vox/backups/*" .
```

## 9. Move to another server

The domain stays, so every identifier stays valid.

1. On the old server, make a backup and copy it out, together with `.env`.
2. On the new server, follow sections 4 and 5 with the same `.env`.
3. Restore the backup.
4. Change the address in DuckDNS, then run `docker compose restart web`, so that Caddy asks for a certificate right away.
5. Check as in section 6, then stop the old server.

### After the free plan

**Make a last backup before the credit or the 6 months end.** Two free places to continue:

- **Oracle Cloud [Always Free](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm)**: an Arm server with up to 2 CPUs and 12 GB, and 200 GB of disk, with no end date. VoX fits. All its base images and Python packages exist for Arm, but it has not been run there yet. Sign-up needs a card, and the account must stay on Always Free. Servers of this type are often unavailable in a region, and Oracle may take back one that is idle for 7 days (processor, network and memory all under 20%). With 4 GB instead of 12, VoX's normal memory use is above that limit.
- **A computer of your own** with Docker, if the router can forward ports 80 and 443 to it.

## 10. Delete everything

After copying the last backup:

1. **EC2 → Instances → Instance state → Terminate instance**. This deletes the disk too.
2. **Elastic IPs → Actions → Release Elastic IP address**. An address costs credit while it is reserved, even unused.
3. Close the account: in [AWS Settings](https://settings.aws.com/) choose the project, then **Close project**. Accounts made with the advanced sign-up are closed from the **Account** page of the console.

## Common problems

| Problem | What to do |
|---|---|
| The browser reports an invalid certificate | The domain must point to the server and port 80 must be open. Compare `dig +short your-name.duckdns.org` with the address, then read `docker compose logs web`. Caddy tries again by itself |
| `up` stops at `semantic-loader` | `docker compose logs semantic-loader` names the file and the HTTP status |
| `core-api` keeps restarting | `docker compose logs core-api` names the wrong setting, usually the placeholder key, or a domain with `https://` or capital letters |
| The first start used a wrong domain | While there is no user data yet: `docker compose down -v`, correct `.env`, start again |
| "Analysis unavailable" in the extension | Several very large pages at once. The language service restarts by itself; try again, or select part of a page |
| The disk fills up | `docker builder prune -f` removes the build cache. The store keeps old versions of its data until it is compacted: `docker compose exec fuseki curl -X POST 'http://localhost:3030/$/compact/vox?deleteOld=true'` |
| "Pool overlaps with other one on this address space" | Another Docker network uses `10.77.0.0/24`. Change the range and both `10.77.0.250` addresses in `docker-compose.prod.yml` |

To try the production configuration on your own computer, set `VOX_DOMAIN=vox.localhost`. Caddy then signs the certificate itself, and the browser shows a warning that you can accept. On Windows, also set `COMPOSE_PATH_SEPARATOR=:` in `.env`. Development and production share the store volume, so use a separate clone with other volume names if you keep development data.
