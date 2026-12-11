#include <bits/stdc++.h>
using namespace std;
int n,m;
string a,b;
int d1[100],d2[100];
int vitri(char x){
    if(x>='A'&&x<='Z'){
        return x-'A'+26;
    }
    else{
        return x-'a';
    }
}
bool kt(){
    for(int i=0;i<52;i++){
        if(d1[i]!=d2[i]){
            return false;
        }
    }
    return true;
}
int main(){
    ios_base::sync_with_stdio(false);
    cin.tie(nullptr);
    freopen("STRING.INP","r",stdin);
    freopen("STRING.OUT","w",stdout);
    cin>>n>>m;
    cin>>a>>b;
    if(n>m){
        cout<<0;
        return 0;
    }
    for(int i=0;i<n;i++){
        d1[vitri(a[i])]++;
        d2[vitri(b[i])]++;
    }
    int dem=0;
    if(kt()==true){
        dem++;
    }
    for(int i=n;i<m;i++){
        d2[vitri(b[i-n])]--;
        d2[vitri(b[i])]++;
        if(kt()==true){
            dem++;
        }
    }
    cout<<dem;
    return 0;
}
