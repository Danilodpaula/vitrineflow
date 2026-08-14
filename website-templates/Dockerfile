FROM nginx:1.31-alpine

COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY shared /usr/share/nginx/html/shared
COPY public /usr/share/nginx/html

EXPOSE 80
