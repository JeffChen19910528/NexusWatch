# Test fixture only: a real net-snmp agent for SNMP protocol tests.
FROM alpine:3.22
RUN apk add --no-cache net-snmp
COPY snmpd.conf /etc/snmp/nexuswatch.conf
CMD ["snmpd", "-f", "-Lo", "-C", "-c", "/etc/snmp/nexuswatch.conf"]
