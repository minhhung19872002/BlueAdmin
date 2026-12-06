# deploy/dev

`blueadmin-client.key.pem` — the private key of the `blueadmin` client at BlueID (request B-01). It is **never** committed
(`.gitignore`). Create it with `openssl ecparam -name prime256v1 -genkey -noout | openssl pkcs8 -topk8 -nocrypt -out blueadmin-client.key.pem`
and give the public JWK to the BlueID operator when registering the client.
