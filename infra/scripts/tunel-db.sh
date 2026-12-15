#!/usr/bin/env bash
# Túnel SSM a la base RDS del ITSC para conectarse con DBeaver o psql.
#
#   infra/scripts/tunel-db.sh            abre el túnel en localhost:5433
#   PORT=5434 infra/scripts/tunel-db.sh  en otro puerto local
#
# La base no tiene acceso desde internet: el túnel pasa por la instancia de Beanstalk
# (Session Manager, sin puertos abiertos). Dejar la terminal abierta mientras se usa;
# Session Manager corta la sesión tras unos 20 minutos sin tráfico: volver a ejecutar.
#
# En DBeaver: host localhost, puerto 5433, base academiadigital, usuario y contraseña de
#   aws ssm get-parameter --with-decryption --name /academiadigital-itsc-prod/backend/db-connection \
#     --query Parameter.Value --output text | tr ';' '\n' | grep -E '^(Username|Password)='
# SSL: require. Cada institución es un esquema (public = ITSC, control = catálogo).
#
# Requiere el entorno aislado (source infra/scripts/aws-env.sh + aws login).
set -euo pipefail

ACCOUNT_ID="740227232235"
REGION="us-east-2"
NAME="academiadigital-itsc-prod"
PORT="${PORT:-5433}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
"$SCRIPT_DIR/assert-account.sh" "$ACCOUNT_ID" >/dev/null
export AWS_REGION="$REGION"

if ss -ltn 2>/dev/null | grep -q ":$PORT "; then
  echo "El puerto $PORT ya está en uso (¿hay otro túnel abierto?). Usa PORT=<otro> o ciérralo." >&2
  exit 1
fi

read -r DB_STATUS DB_HOST < <(aws rds describe-db-instances --db-instance-identifier "$NAME" \
  --query 'DBInstances[0].[DBInstanceStatus,Endpoint.Address]' --output text)
if [[ "$DB_STATUS" != "available" ]]; then
  echo "La base está '$DB_STATUS'. Enciéndela con: infra/scripts/power.sh on" >&2
  exit 1
fi

INSTANCE_ID=$(aws ec2 describe-instances \
  --filters "Name=tag:elasticbeanstalk:environment-name,Values=$NAME" "Name=instance-state-name,Values=running" \
  --query 'Reservations[0].Instances[0].InstanceId' --output text)
if [[ -z "$INSTANCE_ID" || "$INSTANCE_ID" == "None" ]]; then
  echo "No hay una instancia de Beanstalk encendida. Enciéndela con: infra/scripts/power.sh on" >&2
  exit 1
fi

echo "Túnel: localhost:$PORT → $DB_HOST:5432 (vía $INSTANCE_ID). Ctrl+C para cerrarlo."
exec aws ssm start-session --target "$INSTANCE_ID" \
  --document-name AWS-StartPortForwardingSessionToRemoteHost \
  --parameters "host=$DB_HOST,portNumber=5432,localPortNumber=$PORT"
